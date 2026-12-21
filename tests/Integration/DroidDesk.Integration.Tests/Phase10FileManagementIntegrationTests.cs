using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace DroidDesk.Integration.Tests;

public sealed class Phase10FileManagementIntegrationTests : IDisposable
{
    private readonly string _tempDbPath;
    private readonly string _tempFilesRoot;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public Phase10FileManagementIntegrationTests()
    {
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"droiddesk_p1031_{Guid.NewGuid():N}.db");
        _tempFilesRoot = Path.Combine(Path.GetTempPath(), $"droiddesk_p1031_files_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempFilesRoot);

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ControlPlaneDb"] = $"Data Source={_tempDbPath}",
                    ["FileManagement:RootAliases:shared_files"] = _tempFilesRoot,
                    ["FileManagement:MaxUploadBytes"] = (256 * 1024).ToString(),
                    ["FileManagement:ChunkSizeBytes"] = (32 * 1024).ToString()
                });
            });
        });

        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        SqliteConnection.ClearAllPools();
        try { if (File.Exists(_tempDbPath)) { File.Delete(_tempDbPath); } } catch { }
        try { if (Directory.Exists(_tempFilesRoot)) { Directory.Delete(_tempFilesRoot, recursive: true); } } catch { }
    }

    [Fact]
    public async Task AuthenticatedFileLifecycle_UploadOverBufferThreshold_DownloadRenameDelete_MatchesSha256()
    {
        // 1. Register Windows host and Android client with real ECDSA P-256 keys.
        using var winKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var androidKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var rogueKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var winId = await RegisterDeviceAsync("WIN-TEST-01", DeviceRole.WindowsAgent, winKey);
        var androidId = await RegisterDeviceAsync("ANDROID-TEST-01", DeviceRole.AndroidClient, androidKey);
        var rogueId = await RegisterDeviceAsync("ROGUE-TEST-01", DeviceRole.AndroidClient, rogueKey);

        // 2. Pair Android -> Windows (challenge -> initiate -> approve).
        var challengeResp = await SendSignedAsync(HttpMethod.Post, "/api/v1/devices/pair/challenge",
            JsonSerializer.SerializeToUtf8Bytes(new CreatePairingChallengeRequest { TtlSeconds = 300 }),
            "application/json", winId, winKey);
        Assert.Equal(HttpStatusCode.OK, challengeResp.StatusCode);
        using var challengeDoc = JsonDocument.Parse(await challengeResp.Content.ReadAsStringAsync());
        var challengeToken = challengeDoc.RootElement.GetProperty("challengeToken").GetString()!;

        var initSig = Convert.ToBase64String(androidKey.SignData(Encoding.UTF8.GetBytes(challengeToken), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        var pairResp = await SendSignedAsync(HttpMethod.Post, "/api/v1/devices/pair",
            JsonSerializer.SerializeToUtf8Bytes(new InitiatePairingRequest
            {
                TargetDeviceId = winId,
                ChallengeToken = challengeToken,
                InitiatorSignatureBase64 = initSig
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.OK, pairResp.StatusCode);
        using var pairDoc = JsonDocument.Parse(await pairResp.Content.ReadAsStringAsync());
        var pairingSessionId = Guid.Parse(pairDoc.RootElement.GetProperty("pairingSessionId").GetString()!);

        var targetSig = Convert.ToBase64String(winKey.SignData(Encoding.UTF8.GetBytes(pairingSessionId.ToString("D")), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));
        var approveResp = await SendSignedAsync(HttpMethod.Post, "/api/v1/devices/pair/approve",
            JsonSerializer.SerializeToUtf8Bytes(new ApprovePairingRequest
            {
                PairingSessionId = pairingSessionId,
                Approved = true,
                TargetSignatureBase64 = targetSig
            }), "application/json", winId, winKey);
        Assert.Equal(HttpStatusCode.OK, approveResp.StatusCode);

        // 3. Create an active session.
        var sessionResp = await SendSignedAsync(HttpMethod.Post, "/api/v1/sessions",
            JsonSerializer.SerializeToUtf8Bytes(new CreateSessionRequest
            {
                TargetWindowsDeviceId = winId,
                RequestedCapabilities = ["files.manage"]
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.Created, sessionResp.StatusCode);
        using var sessionDoc = JsonDocument.Parse(await sessionResp.Content.ReadAsStringAsync());
        var sessionId = Guid.Parse(sessionDoc.RootElement.GetProperty("sessionId").GetString()!);

        // 4. GET /roots (no absolute path leaked).
        var rootsResp = await SendSignedAsync(HttpMethod.Get, $"/api/v1/devices/{winId}/files/roots",
            [], "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.OK, rootsResp.StatusCode);
        var rootsJson = await rootsResp.Content.ReadAsStringAsync();
        Assert.Contains("shared_files", rootsJson);
        Assert.DoesNotContain(_tempFilesRoot, rootsJson, StringComparison.OrdinalIgnoreCase);

        // 5. Create directory.
        var mkdirResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/mkdir",
            JsonSerializer.SerializeToUtf8Bytes(new CreateDirectoryRequest
            {
                Target = new FileLocationRequest { SessionId = sessionId, RootAlias = "shared_files", RelativePath = "e2e" }
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.Created, mkdirResp.StatusCode);

        // 6. Stream upload 128 KiB (> 64 KiB buffering threshold) and verify SHA-256 on disk!
        var payload = new byte[128 * 1024];
        RandomNumberGenerator.Fill(payload);
        var expectedSha = Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant();
        var uploadPath = $"/api/v1/devices/{winId}/files/upload?rootAlias=shared_files&relativePath=e2e%2Fsample.bin&overwrite=false&sha256={expectedSha}&sessionId={sessionId}";

        var uploadResp = await SendSignedAsync(HttpMethod.Post, uploadPath, payload, "application/octet-stream", androidId, androidKey);
        Assert.Equal(HttpStatusCode.OK, uploadResp.StatusCode);
        var uploadResult = await uploadResp.Content.ReadFromJsonAsync<FileTransferResultDto>();
        Assert.NotNull(uploadResult);
        Assert.Equal(payload.Length, uploadResult!.SizeBytes);
        Assert.Equal(expectedSha, uploadResult.Sha256Hex);

        var diskPath = Path.Combine(_tempFilesRoot, "e2e", "sample.bin");
        Assert.True(File.Exists(diskPath));
        Assert.Equal(expectedSha, Convert.ToHexString(SHA256.HashData(await File.ReadAllBytesAsync(diskPath))).ToLowerInvariant());

        // 7. Download and verify exact SHA-256 match.
        var dlResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/download",
            JsonSerializer.SerializeToUtf8Bytes(new FileLocationRequest
            {
                SessionId = sessionId,
                RootAlias = "shared_files",
                RelativePath = "e2e/sample.bin"
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.OK, dlResp.StatusCode);
        var dlBytes = await dlResp.Content.ReadAsByteArrayAsync();
        Assert.Equal(expectedSha, Convert.ToHexString(SHA256.HashData(dlBytes)).ToLowerInvariant());

        // 8. Tampered upload body must be rejected with 401.
        var tampered = (byte[])payload.Clone();
        tampered[10] ^= 0xFF;
        var tamperedResp = await SendSignedRawAsync(HttpMethod.Post,
            $"/api/v1/devices/{winId}/files/upload?rootAlias=shared_files&relativePath=e2e%2Ftampered.bin&overwrite=true&sessionId={sessionId}",
            signedBody: payload,
            sentBody: tampered,
            contentType: "application/octet-stream",
            deviceId: androidId,
            key: androidKey);
        Assert.Equal(HttpStatusCode.Unauthorized, tamperedResp.StatusCode);
        Assert.False(File.Exists(Path.Combine(_tempFilesRoot, "e2e", "tampered.bin")));

        // 9. Oversized upload (> 256 KiB) must be rejected with 413 and clean temp files.
        var oversized = new byte[300 * 1024];
        var oversizeResp = await SendSignedAsync(HttpMethod.Post,
            $"/api/v1/devices/{winId}/files/upload?rootAlias=shared_files&relativePath=e2e%2Fbig.bin&overwrite=true&sessionId={sessionId}",
            oversized, "application/octet-stream", androidId, androidKey);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, oversizeResp.StatusCode);
        Assert.Empty(Directory.GetFiles(Path.Combine(_tempFilesRoot, "e2e"), ".droiddesk-tmp-*"));

        // 10. Rogue (unpaired) device rejected with 403.
        var rogueResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/list",
            JsonSerializer.SerializeToUtf8Bytes(new FileLocationRequest
            {
                SessionId = sessionId,
                RootAlias = "shared_files",
                RelativePath = ""
            }), "application/json", rogueId, rogueKey);
        Assert.Equal(HttpStatusCode.Forbidden, rogueResp.StatusCode);

        // 11. Traversal rejected with 401.
        var traversalResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/list",
            JsonSerializer.SerializeToUtf8Bytes(new FileLocationRequest
            {
                SessionId = sessionId,
                RootAlias = "shared_files",
                RelativePath = "../outside"
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.Unauthorized, traversalResp.StatusCode);

        // 12. Rename & Delete.
        var renameResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/rename",
            JsonSerializer.SerializeToUtf8Bytes(new RenameFileRequest
            {
                Source = new FileLocationRequest { SessionId = sessionId, RootAlias = "shared_files", RelativePath = "e2e/sample.bin" },
                NewName = "renamed.bin"
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.OK, renameResp.StatusCode);

        var deleteResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/delete",
            JsonSerializer.SerializeToUtf8Bytes(new DeleteFileRequest
            {
                Target = new FileLocationRequest { SessionId = sessionId, RootAlias = "shared_files", RelativePath = "e2e/renamed.bin" }
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.NoContent, deleteResp.StatusCode);
    }

    private async Task<Guid> RegisterDeviceAsync(string name, DeviceRole role, ECDsa key)
    {
        var pubBase64 = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo());
        var resp = await _client.PostAsJsonAsync("/api/v1/devices/register", new RegisterDeviceRequest
        {
            DeviceName = name,
            Role = role,
            PublicKeyBase64 = pubBase64,
            PlatformInfo = "Test"
        });
        Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
        using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return Guid.Parse(doc.RootElement.GetProperty("deviceId").GetString()!);
    }

    private Task<HttpResponseMessage> SendSignedAsync(
        HttpMethod method,
        string pathAndQuery,
        byte[] body,
        string contentType,
        Guid deviceId,
        ECDsa key) =>
        SendSignedRawAsync(method, pathAndQuery, body, body, contentType, deviceId, key);

    private async Task<HttpResponseMessage> SendSignedRawAsync(
        HttpMethod method,
        string pathAndQuery,
        byte[] signedBody,
        byte[] sentBody,
        string contentType,
        Guid deviceId,
        ECDsa key)
    {
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        var nonce = Guid.NewGuid().ToString("N");
        var canonical = AuthHeaders.BuildCanonicalPayload(method.Method, pathAndQuery, timestamp, nonce, signedBody);
        var signature = Convert.ToBase64String(key.SignData(canonical, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

        var req = new HttpRequestMessage(method, pathAndQuery);
        req.Headers.Add(AuthHeaders.DeviceId, deviceId.ToString("D"));
        req.Headers.Add(AuthHeaders.Timestamp, timestamp);
        req.Headers.Add(AuthHeaders.Nonce, nonce);
        req.Headers.Add(AuthHeaders.Signature, signature);
        if (method != HttpMethod.Get)
        {
            req.Content = new ByteArrayContent(sentBody);
            req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        }

        return await _client.SendAsync(req);
    }
}
