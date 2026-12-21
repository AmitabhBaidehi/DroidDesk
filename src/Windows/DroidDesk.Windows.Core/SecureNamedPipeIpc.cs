using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Text.Json;

namespace DroidDesk.Windows.Core;

public sealed record IpcStatusSnapshot(
    string ServiceStatus,
    bool IsRegistered,
    string? DeviceId,
    bool HasActiveRemoteSession,
    DateTimeOffset CapturedAtUtc);

public enum IpcMessageType
{
    GetStatus = 1,
    AgentConnected = 2,
    AgentHeartbeat = 3,
    SessionStateChanged = 4,
    AgentDisconnected = 5,
    AgentHealthSnapshot = 6,
    RequestGracefulShutdown = 7,
    RequestHealthSnapshot = 8,
    StatusResponse = 9,
    Ack = 10,
    Rejected = 11
}

public sealed record IpcMessageEnvelope(
    string Version,
    string RequestId,
    string CorrelationId,
    IpcMessageType MessageType,
    string? PayloadJson = null);

/// <summary>
/// Authenticated local Named Pipe IPC between Windows Service, SessionAgent, and Companion.
/// Uses explicit Windows PipeSecurity ACLs and 4-byte length-prefixed framing (16 KB max).
/// </summary>
[SupportedOSPlatform("windows")]
public static class SecureNamedPipeIpc
{
    public const string PipeName = "DroidDesk.ControlPlane.Ipc";
    public const int MaxMessageBytes = 16_384;

    public static PipeSecurity CreateRestrictedPipeSecurity()
    {
        var security = new PipeSecurity();
        var currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            security.AddAccessRule(new PipeAccessRule(currentUser, PipeAccessRights.ReadWrite, AccessControlType.Allow));
        }

        var systemSid = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
        security.AddAccessRule(new PipeAccessRule(systemSid, PipeAccessRights.FullControl, AccessControlType.Allow));
        return security;
    }

    public static async Task WriteFramedMessageAsync(Stream stream, string json, CancellationToken cancellationToken = default)
    {
        var payload = Encoding.UTF8.GetBytes(json);
        if (payload.Length > MaxMessageBytes)
        {
            throw new InvalidOperationException($"IPC message exceeds {MaxMessageBytes} byte limit.");
        }

        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, cancellationToken);
        await stream.WriteAsync(payload, cancellationToken);
        await stream.FlushAsync(cancellationToken);
    }

    public static async Task<string?> ReadFramedMessageAsync(Stream stream, CancellationToken cancellationToken = default)
    {
        var header = new byte[4];
        int read = await ReadExactAsync(stream, header, cancellationToken);
        if (read == 0)
        {
            return null;
        }

        int length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxMessageBytes)
        {
            throw new InvalidDataException($"Invalid IPC frame length: {length}.");
        }

        var payload = new byte[length];
        await ReadExactAsync(stream, payload, cancellationToken);
        return Encoding.UTF8.GetString(payload);
    }

    private static async Task<int> ReadExactAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int total = 0;
        while (total < buffer.Length)
        {
            int n = await stream.ReadAsync(buffer.AsMemory(total, buffer.Length - total), cancellationToken);
            if (n == 0)
            {
                return total == 0 ? 0 : throw new EndOfStreamException("Unexpected end of IPC stream.");
            }
            total += n;
        }
        return total;
    }

    public static async Task RunServerOnceAsync(
        string pipeName,
        Func<IpcStatusSnapshot> snapshotProvider,
        CancellationToken cancellationToken = default)
    {
        var security = CreateRestrictedPipeSecurity();
        await using var server = NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            security);

        await server.WaitForConnectionAsync(cancellationToken);
        _ = await ReadFramedMessageAsync(server, cancellationToken);
        var env = new IpcMessageEnvelope(
            "1.0",
            Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"),
            IpcMessageType.StatusResponse,
            SerializeStatus(snapshotProvider()));
        await WriteFramedMessageAsync(server, JsonSerializer.Serialize(env), cancellationToken);
    }

    public static async Task<IpcStatusSnapshot?> QueryStatusAsync(
        string pipeName = PipeName,
        int timeoutMs = 2000,
        CancellationToken cancellationToken = default)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeoutMs);
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeoutMs, timeoutCts.Token);
        var req = new IpcMessageEnvelope(
            "1.0",
            Guid.NewGuid().ToString("N"),
            Guid.NewGuid().ToString("N"),
            IpcMessageType.GetStatus,
            "{}");
        await WriteFramedMessageAsync(client, JsonSerializer.Serialize(req), timeoutCts.Token);
        var json = await ReadFramedMessageAsync(client, timeoutCts.Token);
        if (json is null)
        {
            return null;
        }
        var env = JsonSerializer.Deserialize<IpcMessageEnvelope>(json);
        return env?.PayloadJson is null ? null : DeserializeStatus(env.PayloadJson);
    }

    public static string SerializeStatus(IpcStatusSnapshot snapshot) =>
        JsonSerializer.Serialize(snapshot);

    public static IpcStatusSnapshot? DeserializeStatus(string json)
    {
        if (string.IsNullOrWhiteSpace(json) || Encoding.UTF8.GetByteCount(json) > MaxMessageBytes)
        {
            return null;
        }

        return JsonSerializer.Deserialize<IpcStatusSnapshot>(json);
    }

    public static async Task RunBidirectionalServerOnceAsync(
        string pipeName,
        Func<IpcMessageEnvelope, IpcMessageEnvelope> handler,
        CancellationToken cancellationToken = default)
    {
        var security = CreateRestrictedPipeSecurity();
        await using var server = NamedPipeServerStreamAcl.Create(
            pipeName,
            PipeDirection.InOut,
            1,
            PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous,
            0,
            0,
            security);

        await server.WaitForConnectionAsync(cancellationToken);
        var reqJson = await ReadFramedMessageAsync(server, cancellationToken);
        if (reqJson is null)
        {
            return;
        }

        IpcMessageEnvelope response;
        try
        {
            var req = JsonSerializer.Deserialize<IpcMessageEnvelope>(reqJson);
            if (req is null || req.Version != "1.0" || !Enum.IsDefined(req.MessageType))
            {
                response = new IpcMessageEnvelope("1.0", Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), IpcMessageType.Rejected);
            }
            else
            {
                response = handler(req);
            }
        }
        catch (JsonException)
        {
            response = new IpcMessageEnvelope("1.0", Guid.NewGuid().ToString("N"), Guid.NewGuid().ToString("N"), IpcMessageType.Rejected);
        }

        await WriteFramedMessageAsync(server, JsonSerializer.Serialize(response), cancellationToken);
    }

    public static async Task<IpcMessageEnvelope?> SendEnvelopeAsync(
        string pipeName,
        IpcMessageEnvelope request,
        int timeoutMs = 2000,
        CancellationToken cancellationToken = default)
    {
        await using var client = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await client.ConnectAsync(timeoutMs, cancellationToken);
        await WriteFramedMessageAsync(client, JsonSerializer.Serialize(request), cancellationToken);
        var respJson = await ReadFramedMessageAsync(client, cancellationToken);
        return respJson is null ? null : JsonSerializer.Deserialize<IpcMessageEnvelope>(respJson);
    }
}
