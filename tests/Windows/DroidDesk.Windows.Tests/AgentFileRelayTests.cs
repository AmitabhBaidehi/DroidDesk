using System.Security.Cryptography;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using DroidDesk.Server.Signaling;
using DroidDesk.Windows.Files;
using DroidDesk.Windows.SessionAgent;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class AgentFileRelayTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly SandboxedFileService _fileService;
    private readonly Guid _androidId = Guid.NewGuid();
    private readonly Guid _rogueAndroidId = Guid.NewGuid();
    private readonly Guid _winA = Guid.NewGuid();
    private readonly Guid _winB = Guid.NewGuid();
    private readonly Guid _sessionId = Guid.NewGuid();

    public AgentFileRelayTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"droiddesk_relay_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _fileService = new SandboxedFileService(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["shared_files"] = _tempRoot },
            maxUploadBytes: 2 * 1024 * 1024,
            chunkSizeBytes: 64 * 1024);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task RelayService_RoutesToTargetDevice_RejectsSpoofedResponse_AndHandlesDisconnectReconnect()
    {
        var relay = new AgentFileRelayService();
        relay.RegisterAgentConnection(_winA, "conn-a-1");
        relay.RegisterAgentConnection(_winB, "conn-b-1");

        string? routedConn = null;
        var req = new FileRelayRequestDto
        {
            CorrelationId = "corr-1",
            OperationType = FileRelayOperationType.ListRoots,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        };

        var task = relay.SendRequestAsync(req, (connId, r) =>
        {
            routedConn = connId;
            // Rogue winB attempts to spoof response for winA's correlationId -> rejected!
            Assert.False(relay.CompleteRequest(_winB, new FileRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true,
                PayloadJson = "{}"
            }));

            // Legitimate winA completes request -> accepted!
            Assert.True(relay.CompleteRequest(_winA, new FileRelayResponseDto
            {
                CorrelationId = r.CorrelationId,
                ResponderDeviceId = _winA,
                Success = true,
                PayloadJson = "{\"roots\":[\"shared_files\"]}"
            }));
            return Task.CompletedTask;
        });

        var resp = await task;
        Assert.Equal("conn-a-1", routedConn);
        Assert.True(resp.Success);
        Assert.Equal(_winA, resp.ResponderDeviceId);

        // Replayed correlationId rejected!
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            relay.SendRequestAsync(req, (_, _) => Task.CompletedTask));

        // Disconnect cancels in-flight request for winA.
        var req2 = req with { CorrelationId = "corr-2" };
        var pendingTask = relay.SendRequestAsync(req2, (_, _) =>
        {
            relay.UnregisterConnection("conn-a-1");
            return Task.CompletedTask;
        });
        var cancelledResp = await pendingTask;
        Assert.False(cancelledResp.Success);
        Assert.Equal("AGENT_DISCONNECTED", cancelledResp.ErrorCode);
        Assert.False(relay.IsAgentConnected(_winA));

        // Reconnect restores availability without affecting winB.
        relay.RegisterAgentConnection(_winA, "conn-a-2");
        Assert.True(relay.IsAgentConnected(_winA));
        Assert.Equal("conn-a-2", relay.GetAgentConnectionId(_winA));
        Assert.True(relay.IsAgentConnected(_winB));
    }

    [Fact]
    public async Task RelayService_EnforcesRequestTimeout()
    {
        var relay = new AgentFileRelayService();
        relay.RegisterAgentConnection(_winA, "conn-timeout");

        var req = new FileRelayRequestDto
        {
            CorrelationId = "corr-timeout",
            OperationType = FileRelayOperationType.ListRoots,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        };

        await Assert.ThrowsAsync<TimeoutException>(() =>
            relay.SendRequestAsync(req, (_, _) => Task.CompletedTask, TimeSpan.FromMilliseconds(100)));
    }

    [Fact]
    public async Task AgentFileRelayHandler_StreamsLargeUploadAndDownload_WithSha256Verification()
    {
        var relay = new AgentFileRelayService();
        relay.RegisterAgentConnection(_winA, "conn-a");
        using var handler = new AgentFileRelayHandler(
            _winA,
            _fileService,
            (caller, session) => caller == _androidId && session == _sessionId);

        // Unauthorized caller rejected at receiving Agent!
        var unauthResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "unauth-1",
            OperationType = FileRelayOperationType.ListRoots,
            CallerDeviceId = _rogueAndroidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        });
        Assert.False(unauthResp.Success);
        Assert.Equal("SESSION_UNAUTHORIZED", unauthResp.ErrorCode);

        // Wrong target device rejected!
        var wrongTargetResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "wrong-target-1",
            OperationType = FileRelayOperationType.ListRoots,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winB,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10)
        });
        Assert.False(wrongTargetResp.Success);
        Assert.Equal("TARGET_MISMATCH", wrongTargetResp.ErrorCode);

        // Large 200 KiB upload across 4 bounded 64 KiB chunks.
        var payload = new byte[200 * 1024];
        RandomNumberGenerator.Fill(payload);
        var expectedSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var transferId = Guid.NewGuid();

        var beginResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "up-begin",
            OperationType = FileRelayOperationType.UploadBegin,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayUploadBeginDto
            {
                TransferId = transferId,
                Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "stream.bin" },
                Overwrite = false,
                ExpectedSizeBytes = payload.Length,
                ExpectedSha256Hex = expectedSha
            })
        });
        Assert.True(beginResp.Success);

        // Cross-session chunk injection must fail!
        var crossSessionChunk = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "up-cross",
            OperationType = FileRelayOperationType.UploadChunk,
            CallerDeviceId = _rogueAndroidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayChunkDto
            {
                TransferId = transferId,
                CorrelationId = "up-cross",
                CallerDeviceId = _rogueAndroidId,
                TargetDeviceId = _winA,
                SessionId = _sessionId,
                ChunkIndex = 0,
                DataBase64 = Convert.ToBase64String(new byte[] { 1, 2, 3 }),
                IsLastChunk = false
            })
        });
        Assert.False(crossSessionChunk.Success);
        Assert.Equal("SESSION_UNAUTHORIZED", crossSessionChunk.ErrorCode);

        const int chunkSize = 64 * 1024;
        int chunkIdx = 0;
        for (int offset = 0; offset < payload.Length; offset += chunkSize)
        {
            int count = Math.Min(chunkSize, payload.Length - offset);
            var chunkResp = await handler.HandleRequestAsync(new FileRelayRequestDto
            {
                CorrelationId = $"up-chunk-{chunkIdx}",
                OperationType = FileRelayOperationType.UploadChunk,
                CallerDeviceId = _androidId,
                TargetDeviceId = _winA,
                SessionId = _sessionId,
                ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
                PayloadJson = JsonSerializer.Serialize(new FileRelayChunkDto
                {
                    TransferId = transferId,
                    CorrelationId = $"up-chunk-{chunkIdx}",
                    CallerDeviceId = _androidId,
                    TargetDeviceId = _winA,
                    SessionId = _sessionId,
                    ChunkIndex = chunkIdx++,
                    DataBase64 = Convert.ToBase64String(payload, offset, count),
                    IsLastChunk = false
                })
            });
            Assert.True(chunkResp.Success);
        }

        var commitResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "up-commit",
            OperationType = FileRelayOperationType.UploadCommit,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayUploadCommitDto
            {
                TransferId = transferId,
                ExpectedSha256Hex = expectedSha
            })
        });
        Assert.True(commitResp.Success);
        var uploadResult = JsonSerializer.Deserialize<FileTransferResultDto>(commitResp.PayloadJson!, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
        Assert.Equal(expectedSha, uploadResult.Sha256Hex);
        Assert.Equal(payload.Length, uploadResult.SizeBytes);

        // Stream download back through bounded relay channel!
        var dlTransferId = Guid.NewGuid();
        var reader = relay.OpenDownloadStream(dlTransferId, _androidId, _winA, _sessionId);
        var dlTask = handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "dl-begin",
            OperationType = FileRelayOperationType.DownloadBegin,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayDownloadBeginDto
            {
                TransferId = dlTransferId,
                Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "stream.bin" },
                ChunkSizeBytes = 64 * 1024
            })
        }, (chunk, ct) => relay.DeliverDownloadChunkAsync(_winA, chunk, ct));

        using var received = new MemoryStream();
        await foreach (var chunk in reader.ReadAllAsync())
        {
            if (!string.IsNullOrEmpty(chunk.DataBase64))
            {
                var bytes = Convert.FromBase64String(chunk.DataBase64);
                await received.WriteAsync(bytes);
            }
            if (chunk.IsLastChunk)
            {
                break;
            }
        }

        var dlResp = await dlTask;
        Assert.True(dlResp.Success);
        Assert.Equal(expectedSha, Convert.ToHexString(SHA256.HashData(received.ToArray())).ToLowerInvariant());
    }

    [Fact]
    public async Task AgentFileRelayHandler_HashMismatchAndDisconnect_CleanUpTempFiles()
    {
        using var handler = new AgentFileRelayHandler(_winA, _fileService);

        // 1. Hash mismatch deletes temp file.
        var badId = Guid.NewGuid();
        Assert.True((await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "bad-begin",
            OperationType = FileRelayOperationType.UploadBegin,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayUploadBeginDto
            {
                TransferId = badId,
                Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "bad.bin" },
                Overwrite = true,
                ExpectedSha256Hex = new string('f', 64)
            })
        })).Success);

        Assert.True((await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "bad-chunk",
            OperationType = FileRelayOperationType.UploadChunk,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayChunkDto
            {
                TransferId = badId,
                CorrelationId = "bad-chunk",
                CallerDeviceId = _androidId,
                TargetDeviceId = _winA,
                SessionId = _sessionId,
                ChunkIndex = 0,
                DataBase64 = Convert.ToBase64String(new byte[] { 1, 2, 3, 4 }),
                IsLastChunk = false
            })
        })).Success);

        var commitResp = await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "bad-commit",
            OperationType = FileRelayOperationType.UploadCommit,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayUploadCommitDto { TransferId = badId })
        });
        Assert.False(commitResp.Success);
        Assert.Equal("HASH_MISMATCH", commitResp.ErrorCode);
        Assert.False(File.Exists(Path.Combine(_tempRoot, "bad.bin")));
        Assert.Empty(Directory.GetFiles(_tempRoot, ".droiddesk-relay-tmp-*"));

        // 2. Agent disconnect mid-upload cleans up temp file automatically.
        var dcId = Guid.NewGuid();
        Assert.True((await handler.HandleRequestAsync(new FileRelayRequestDto
        {
            CorrelationId = "dc-begin",
            OperationType = FileRelayOperationType.UploadBegin,
            CallerDeviceId = _androidId,
            TargetDeviceId = _winA,
            SessionId = _sessionId,
            ExpiresAtUtc = DateTimeOffset.UtcNow.AddSeconds(10),
            PayloadJson = JsonSerializer.Serialize(new FileRelayUploadBeginDto
            {
                TransferId = dcId,
                Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "dc.bin" },
                Overwrite = true
            })
        })).Success);
        Assert.Equal(1, handler.ActiveUploadCount);

        handler.HandleDisconnect();
        Assert.Equal(0, handler.ActiveUploadCount);
        Assert.Empty(Directory.GetFiles(_tempRoot, ".droiddesk-relay-tmp-*"));
    }
}
