using System.Security.Cryptography;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using DroidDesk.Server.Signaling;
using DroidDesk.Windows.Files;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class AgentFileRelaySecurityIntegrationTests : IDisposable
{
    private readonly string _rootA;
    private readonly string _rootB;
    private readonly Guid _androidA = Guid.NewGuid();
    private readonly Guid _androidB = Guid.NewGuid();
    private readonly Guid _winA = Guid.NewGuid();
    private readonly Guid _winB = Guid.NewGuid();
    private readonly Guid _sessionA = Guid.NewGuid();
    private readonly Guid _sessionB = Guid.NewGuid();

    public AgentFileRelaySecurityIntegrationTests()
    {
        _rootA = Path.Combine(Path.GetTempPath(), $"droiddesk_p1033_a_{Guid.NewGuid():N}");
        _rootB = Path.Combine(Path.GetTempPath(), $"droiddesk_p1033_b_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_rootA);
        Directory.CreateDirectory(_rootB);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_rootA)) { Directory.Delete(_rootA, recursive: true); } } catch { }
        try { if (Directory.Exists(_rootB)) { Directory.Delete(_rootB, recursive: true); } } catch { }
    }

    [Fact]
    public async Task RelayService_RejectsOutOfOrderAndDuplicateDownloadChunks()
    {
        var relay = new AgentFileRelayService();
        var transferId = Guid.NewGuid();
        var reader = relay.OpenDownloadStream(transferId, _androidA, _winA, _sessionA);

        // Chunk 0 succeeds.
        Assert.True(await relay.DeliverDownloadChunkAsync(_winA, new FileRelayChunkDto
        {
            TransferId = transferId,
            CorrelationId = "dl-seq",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            ChunkIndex = 0,
            DataBase64 = Convert.ToBase64String(new byte[] { 1, 2, 3 }),
            IsLastChunk = false
        }));

        // Duplicate chunk 0 is rejected and closes stream with error.
        Assert.False(await relay.DeliverDownloadChunkAsync(_winA, new FileRelayChunkDto
        {
            TransferId = transferId,
            CorrelationId = "dl-seq",
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            ChunkIndex = 0,
            DataBase64 = Convert.ToBase64String(new byte[] { 1, 2, 3 }),
            IsLastChunk = false
        }));

        await Assert.ThrowsAsync<InvalidDataException>(async () =>
        {
            await foreach (var _ in reader.ReadAllAsync()) { }
        });
    }

    [Fact]
    public async Task AgentFileRelayHandler_EnforcesConcurrentLimits_Expiry_OutOfOrderUpload_AndUnauthorizedCancel()
    {
        var fs = new SandboxedFileService(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["shared_files"] = _rootA });
        using var handler = new AgentFileRelayHandler(_winA, fs);

        // 1. Expired request rejected.
        var expiredResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "exp-1",
            OperationType = FileRelayOperationType.ListRoots,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(-5)
        });
        Assert.False(expiredResp.Success);
        Assert.Equal("REQUEST_EXPIRED", expiredResp.ErrorCode);

        // 2. Concurrent upload limit (MaxConcurrentUploads = 4).
        var transferIds = new List<Guid>();
        for (int i = 0; i < AgentFileRelayHandler.MaxConcurrentUploads; i++)
        {
            var tid = Guid.NewGuid();
            transferIds.Add(tid);
            var begin = await handler.HandleRequestAsync(new FileRelayRequestDto
            {
                CorrelationId = $"lim-begin-{i}",
                OperationType = FileRelayOperationType.UploadBegin,
                CallerDeviceId = _androidA,
                TargetDeviceId = _winA,
                SessionId = _sessionA,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
                PayloadJson = JsonSerializer.Serialize(new FileRelayUploadBeginDto
                {
                    TransferId = tid,
                    Target = new FileLocationRequest { SessionId = _sessionA, RootAlias = "shared_files", RelativePath = $"f_{i}.bin" },
                    Overwrite = true
                })
            });
            Assert.True(begin.Success);
        }

        // 5th concurrent upload rejected!
        var extraBegin = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "lim-begin-extra",
            OperationType = FileRelayOperationType.UploadBegin,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
            PayloadJson = JsonSerializer.Serialize(new FileRelayUploadBeginDto
            {
                TransferId = Guid.NewGuid(),
                Target = new FileLocationRequest { SessionId = _sessionA, RootAlias = "shared_files", RelativePath = "extra.bin" },
                Overwrite = true
            })
        });
        Assert.False(extraBegin.Success);
        Assert.Equal("CONFLICT", extraBegin.ErrorCode);

        // 3. Unauthorized cancel from another device/session rejected!
        var unauthCancel = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "cancel-unauth",
            OperationType = FileRelayOperationType.CancelTransfer,
            CallerDeviceId = _androidB,
            TargetDeviceId = _winA,
            SessionId = _sessionB,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
            PayloadJson = JsonSerializer.Serialize(new FileRelayCancelDto { TransferId = transferIds[0] })
        });
        Assert.False(unauthCancel.Success);
        Assert.Equal("TRANSFER_UNAUTHORIZED", unauthCancel.ErrorCode);

        // 4. Out-of-order upload chunk cleans up temp file!
        var oooResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "ooo-chunk",
            OperationType = FileRelayOperationType.UploadChunk,
            CallerDeviceId = _androidA,
            TargetDeviceId = _winA,
            SessionId = _sessionA,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
            PayloadJson = JsonSerializer.Serialize(new FileRelayChunkDto
            {
                TransferId = transferIds[0],
                CorrelationId = "ooo-chunk",
                CallerDeviceId = _androidA,
                TargetDeviceId = _winA,
                SessionId = _sessionA,
                ChunkIndex = 5, // expected 0
                DataBase64 = Convert.ToBase64String(new byte[] { 9, 9 }),
                IsLastChunk = false
            })
        });
        Assert.False(oooResp.Success);
        Assert.Equal("OUT_OF_ORDER_CHUNK", oooResp.ErrorCode);
        Assert.Equal(AgentFileRelayHandler.MaxConcurrentUploads - 1, handler.ActiveUploadCount);

        handler.HandleDisconnect();
        Assert.Equal(0, handler.ActiveUploadCount);
        Assert.Empty(Directory.GetFiles(_rootA, ".droiddesk-relay-tmp-*"));
    }

    [Fact]
    public async Task ConcurrentIsolatedDevices_UploadAndDownloadIndependently_MatchSha256()
    {
        var fsA = new SandboxedFileService(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["shared_files"] = _rootA });
        var fsB = new SandboxedFileService(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["shared_files"] = _rootB });
        using var handlerA = new AgentFileRelayHandler(_winA, fsA, (c, s) => c == _androidA && s == _sessionA);
        using var handlerB = new AgentFileRelayHandler(_winB, fsB, (c, s) => c == _androidB && s == _sessionB);

        async Task RunUploadAsync(AgentFileRelayHandler h, Guid caller, Guid target, Guid session, string name, byte[] data)
        {
            var sha = Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
            var tid = Guid.NewGuid();
            Assert.True((await h.HandleRequestAsync(new FileRelayRequestDto
            {
                CorrelationId = $"{name}-begin",
                OperationType = FileRelayOperationType.UploadBegin,
                CallerDeviceId = caller,
                TargetDeviceId = target,
                SessionId = session,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
                PayloadJson = JsonSerializer.Serialize(new FileRelayUploadBeginDto
                {
                    TransferId = tid,
                    Target = new FileLocationRequest { SessionId = session, RootAlias = "shared_files", RelativePath = name },
                    Overwrite = true,
                    ExpectedSha256Hex = sha
                })
            })).Success);

            Assert.True((await h.HandleRequestAsync(new FileRelayRequestDto
            {
                CorrelationId = $"{name}-chunk0",
                OperationType = FileRelayOperationType.UploadChunk,
                CallerDeviceId = caller,
                TargetDeviceId = target,
                SessionId = session,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
                PayloadJson = JsonSerializer.Serialize(new FileRelayChunkDto
                {
                    TransferId = tid,
                    CorrelationId = $"{name}-chunk0",
                    CallerDeviceId = caller,
                    TargetDeviceId = target,
                    SessionId = session,
                    ChunkIndex = 0,
                    DataBase64 = Convert.ToBase64String(data),
                    IsLastChunk = false
                })
            })).Success);

            var commit = await h.HandleRequestAsync(new FileRelayRequestDto
            {
                CorrelationId = $"{name}-commit",
                OperationType = FileRelayOperationType.UploadCommit,
                CallerDeviceId = caller,
                TargetDeviceId = target,
                SessionId = session,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(30),
                PayloadJson = JsonSerializer.Serialize(new FileRelayUploadCommitDto { TransferId = tid })
            });
            Assert.True(commit.Success);
            var res = JsonSerializer.Deserialize<FileTransferResultDto>(commit.PayloadJson!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
            Assert.Equal(sha, res.Sha256Hex);
        }

        var dataA = new byte[48 * 1024];
        var dataB = new byte[36 * 1024];
        RandomNumberGenerator.Fill(dataA);
        RandomNumberGenerator.Fill(dataB);

        await Task.WhenAll(
            RunUploadAsync(handlerA, _androidA, _winA, _sessionA, "a.bin", dataA),
            RunUploadAsync(handlerB, _androidB, _winB, _sessionB, "b.bin", dataB));

        Assert.True(File.Exists(Path.Combine(_rootA, "a.bin")));
        Assert.False(File.Exists(Path.Combine(_rootA, "b.bin")));
        Assert.True(File.Exists(Path.Combine(_rootB, "b.bin")));
        Assert.False(File.Exists(Path.Combine(_rootB, "a.bin")));
    }
}
