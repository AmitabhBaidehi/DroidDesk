using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace DroidDesk.Integration.Tests;

public sealed class Phase1EndToEndTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public Phase1EndToEndTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task FullLifecycle_RegisterPairHeartbeatStatusAndRevoke_WorksEndToEnd()
    {
        using var winKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var androidKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        // 1. Register Windows Agent
        var winRegResp = await _client.PostAsJsonAsync("/api/v1/devices/register", new RegisterDeviceRequest
        {
            DeviceName = "WORKSTATION-01",
            Role = DeviceRole.WindowsAgent,
            PublicKeyBase64 = Convert.ToBase64String(winKey.ExportSubjectPublicKeyInfo()),
            PlatformInfo = "Windows 11"
        });
        Assert.Equal(HttpStatusCode.Created, winRegResp.StatusCode);
        var winReg = (await winRegResp.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;

        // 2. Register Android Client
        var androidRegResp = await _client.PostAsJsonAsync("/api/v1/devices/register", new RegisterDeviceRequest
        {
            DeviceName = "Pixel-9",
            Role = DeviceRole.AndroidClient,
            PublicKeyBase64 = Convert.ToBase64String(androidKey.ExportSubjectPublicKeyInfo()),
            PlatformInfo = "Android 15"
        });
        Assert.Equal(HttpStatusCode.Created, androidRegResp.StatusCode);
        var androidReg = (await androidRegResp.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;

        // 3. Windows creates pairing challenge
        var challengeResp = await SendSignedAsync(
            HttpMethod.Post,
            "/api/v1/devices/pair/challenge",
            new CreatePairingChallengeRequest { TtlSeconds = 120 },
            winReg.DeviceId,
            winKey);
        Assert.Equal(HttpStatusCode.OK, challengeResp.StatusCode);
        var challenge = (await challengeResp.Content.ReadFromJsonAsync<CreatePairingChallengeResponse>())!;

        // 4. Android initiates pairing
        var initSig = androidKey.SignData(
            Encoding.UTF8.GetBytes(challenge.ChallengeToken),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

        var pairResp = await SendSignedAsync(
            HttpMethod.Post,
            "/api/v1/devices/pair",
            new InitiatePairingRequest
            {
                TargetDeviceId = winReg.DeviceId,
                ChallengeToken = challenge.ChallengeToken,
                InitiatorSignatureBase64 = Convert.ToBase64String(initSig)
            },
            androidReg.DeviceId,
            androidKey);
        Assert.Equal(HttpStatusCode.OK, pairResp.StatusCode);
        var pairInit = (await pairResp.Content.ReadFromJsonAsync<InitiatePairingResponse>())!;

        // 5. Replay of same challenge must fail
        var replayResp = await SendSignedAsync(
            HttpMethod.Post,
            "/api/v1/devices/pair",
            new InitiatePairingRequest
            {
                TargetDeviceId = winReg.DeviceId,
                ChallengeToken = challenge.ChallengeToken,
                InitiatorSignatureBase64 = Convert.ToBase64String(initSig)
            },
            androidReg.DeviceId,
            androidKey);
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);

        // 6. Windows approves pairing
        var approveSig = winKey.SignData(
            Encoding.UTF8.GetBytes(pairInit.PairingSessionId.ToString("D")),
            HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence);

        var approveResp = await SendSignedAsync(
            HttpMethod.Post,
            "/api/v1/devices/pair/approve",
            new ApprovePairingRequest
            {
                PairingSessionId = pairInit.PairingSessionId,
                Approved = true,
                TargetSignatureBase64 = Convert.ToBase64String(approveSig)
            },
            winReg.DeviceId,
            winKey);
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        // 7. Windows sends authenticated heartbeat
        var hbResp = await SendSignedAsync(
            HttpMethod.Post,
            "/api/v1/devices/heartbeat",
            new DeviceHeartbeatRequest
            {
                Hostname = "WORKSTATION-01",
                WindowsVersion = "Windows 11 24H2",
                AgentVersion = "0.1.0",
                SystemSummary = new SystemSummaryDto
                {
                    CpuUsagePercent = 12.5,
                    TotalMemoryBytes = 32_000_000_000,
                    AvailableMemoryBytes = 16_000_000_000,
                    Disks = [new DiskUsageDto { VolumeName = "C:\\", TotalBytes = 500_000_000_000, FreeBytes = 250_000_000_000 }],
                    CapturedAtUtc = DateTimeOffset.UtcNow
                }
            },
            winReg.DeviceId,
            winKey);
        Assert.Equal(HttpStatusCode.OK, hbResp.StatusCode);

        // 8. Android queries Windows status
        var statusResp = await SendSignedAsync<object?>(
            HttpMethod.Get,
            $"/api/v1/devices/{winReg.DeviceId}/status",
            null,
            androidReg.DeviceId,
            androidKey);
        Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
        var status = (await statusResp.Content.ReadFromJsonAsync<DeviceStatusDetailDto>())!;
        Assert.True(status.IsOnline);
        Assert.Equal(DeviceStatus.Paired, status.Status);
        Assert.Equal(12.5, status.LatestSystemSummary?.CpuUsagePercent);

        // 9. Revoke Windows device and verify immediate rejection
        var revokeResp = await SendSignedAsync<object?>(
            HttpMethod.Delete,
            $"/api/v1/devices/{winReg.DeviceId}",
            null,
            androidReg.DeviceId,
            androidKey);
        Assert.Equal(HttpStatusCode.NoContent, revokeResp.StatusCode);

        var postRevokeHb = await SendSignedAsync(
            HttpMethod.Post,
            "/api/v1/devices/heartbeat",
            new DeviceHeartbeatRequest
            {
                Hostname = "WORKSTATION-01",
                WindowsVersion = "Windows 11 24H2",
                AgentVersion = "0.1.0",
                SystemSummary = new SystemSummaryDto
                {
                    CpuUsagePercent = 15.0,
                    TotalMemoryBytes = 32_000_000_000,
                    AvailableMemoryBytes = 16_000_000_000,
                    Disks = [],
                    CapturedAtUtc = DateTimeOffset.UtcNow
                }
            },
            winReg.DeviceId,
            winKey);
        Assert.Equal(HttpStatusCode.Unauthorized, postRevokeHb.StatusCode);
    }

    private async Task<HttpResponseMessage> SendSignedAsync<T>(
        HttpMethod method,
        string pathAndQuery,
        T? payload,
        Guid deviceId,
        ECDsa key)
    {
        var bodyBytes = payload is null ? Array.Empty<byte>() : JsonSerializer.SerializeToUtf8Bytes(payload);
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var canonical = AuthHeaders.BuildCanonicalPayload(method.Method, pathAndQuery, timestamp, nonce, bodyBytes);
        var sig = Convert.ToBase64String(key.SignData(canonical, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

        using var msg = new HttpRequestMessage(method, pathAndQuery);
        if (payload is not null)
        {
            msg.Content = new ByteArrayContent(bodyBytes);
            msg.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }
        msg.Headers.Add(AuthHeaders.DeviceId, deviceId.ToString("D"));
        msg.Headers.Add(AuthHeaders.Timestamp, timestamp);
        msg.Headers.Add(AuthHeaders.Nonce, nonce);
        msg.Headers.Add(AuthHeaders.Signature, sig);

        return await _client.SendAsync(msg);
    }

    [Fact]
    public async Task ReplayedNonce_And_OversizedSignature_AreRejected()
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var regResp = await _client.PostAsJsonAsync("/api/v1/devices/register", new RegisterDeviceRequest
        {
            DeviceName = "REPLAY-TEST-PC",
            Role = DeviceRole.WindowsAgent,
            PublicKeyBase64 = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
            PlatformInfo = "Windows 11"
        });
        Assert.Equal(HttpStatusCode.Created, regResp.StatusCode);
        var reg = (await regResp.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;

        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        var canonical = AuthHeaders.BuildCanonicalPayload("GET", "/api/v1/devices", timestamp, nonce, Array.Empty<byte>());
        var sig = Convert.ToBase64String(key.SignData(canonical, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

        // First request succeeds
        using var msg1 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices");
        msg1.Headers.Add(AuthHeaders.DeviceId, reg.DeviceId.ToString("D"));
        msg1.Headers.Add(AuthHeaders.Timestamp, timestamp);
        msg1.Headers.Add(AuthHeaders.Nonce, nonce);
        msg1.Headers.Add(AuthHeaders.Signature, sig);
        var resp1 = await _client.SendAsync(msg1);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);

        // Replay with same nonce must be rejected
        using var msg2 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices");
        msg2.Headers.Add(AuthHeaders.DeviceId, reg.DeviceId.ToString("D"));
        msg2.Headers.Add(AuthHeaders.Timestamp, timestamp);
        msg2.Headers.Add(AuthHeaders.Nonce, nonce);
        msg2.Headers.Add(AuthHeaders.Signature, sig);
        var resp2 = await _client.SendAsync(msg2);
        Assert.Equal(HttpStatusCode.Unauthorized, resp2.StatusCode);

        // Oversized signature must be rejected
        using var msg3 = new HttpRequestMessage(HttpMethod.Get, "/api/v1/devices");
        msg3.Headers.Add(AuthHeaders.DeviceId, reg.DeviceId.ToString("D"));
        msg3.Headers.Add(AuthHeaders.Timestamp, timestamp);
        msg3.Headers.Add(AuthHeaders.Nonce, Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant());
        msg3.Headers.Add(AuthHeaders.Signature, new string('A', 600));
        var resp3 = await _client.SendAsync(msg3);
        Assert.Equal(HttpStatusCode.Unauthorized, resp3.StatusCode);
    }
}
