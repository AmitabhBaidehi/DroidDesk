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

public sealed class Phase10RelayModeIntegrationTests : IDisposable
{
    private readonly string _tempDbPath;
    private readonly string _apiHostRoot;
    private readonly WebApplicationFactory<Program> _factory;
    private readonly HttpClient _client;

    public Phase10RelayModeIntegrationTests()
    {
        _tempDbPath = Path.Combine(Path.GetTempPath(), $"droiddesk_p1033_{Guid.NewGuid():N}.db");
        _apiHostRoot = Path.Combine(Path.GetTempPath(), $"droiddesk_p1033_host_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_apiHostRoot);
        // Place a decoy file on the API host to prove Relay mode NEVER reads or touches it.
        File.WriteAllText(Path.Combine(_apiHostRoot, "api_host_secret.txt"), "SHOULD_NEVER_BE_RETURNED");

        _factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, cfg) =>
            {
                cfg.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["ConnectionStrings:ControlPlaneDb"] = $"Data Source={_tempDbPath}",
                    ["FileManagement:Mode"] = "Relay",
                    ["FileManagement:RootAliases:shared_files"] = _apiHostRoot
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
        try { if (Directory.Exists(_apiHostRoot)) { Directory.Delete(_apiHostRoot, recursive: true); } } catch { }
    }

    [Fact]
    public async Task RelayMode_WhenAgentOffline_Returns503_AndNeverAccessesApiHostFilesystem()
    {
        using var winKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var androidKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var winId = await RegisterDeviceAsync("WIN-RELAY-OFFLINE", DeviceRole.WindowsAgent, winKey);
        var androidId = await RegisterDeviceAsync("ANDROID-RELAY-01", DeviceRole.AndroidClient, androidKey);

        // Pair Android -> Windows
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

        // 1. GET /roots -> 503 AGENT_OFFLINE
        var rootsResp = await SendSignedAsync(HttpMethod.Get, $"/api/v1/devices/{winId}/files/roots",
            [], "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, rootsResp.StatusCode);
        Assert.Contains("AGENT_OFFLINE", await rootsResp.Content.ReadAsStringAsync());

        // 2. POST /list -> 503 AGENT_OFFLINE (must NEVER expose api_host_secret.txt!)
        var listResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/list",
            JsonSerializer.SerializeToUtf8Bytes(new FileLocationRequest
            {
                SessionId = Guid.Empty,
                RootAlias = "shared_files",
                RelativePath = ""
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, listResp.StatusCode);
        var listBody = await listResp.Content.ReadAsStringAsync();
        Assert.Contains("AGENT_OFFLINE", listBody);
        Assert.DoesNotContain("api_host_secret.txt", listBody);

        // 3. POST /download -> 503 AGENT_OFFLINE
        var dlResp = await SendSignedAsync(HttpMethod.Post, $"/api/v1/devices/{winId}/files/download",
            JsonSerializer.SerializeToUtf8Bytes(new FileLocationRequest
            {
                SessionId = Guid.Empty,
                RootAlias = "shared_files",
                RelativePath = "api_host_secret.txt"
            }), "application/json", androidId, androidKey);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, dlResp.StatusCode);
        Assert.DoesNotContain("SHOULD_NEVER_BE_RETURNED", await dlResp.Content.ReadAsStringAsync());

        // 4. POST /upload -> 503 AGENT_OFFLINE (must NOT write to API host!)
        var upResp = await SendSignedAsync(HttpMethod.Post,
            $"/api/v1/devices/{winId}/files/upload?rootAlias=shared_files&relativePath=should_not_exist.txt&overwrite=true",
            Encoding.UTF8.GetBytes("test"), "application/octet-stream", androidId, androidKey);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, upResp.StatusCode);
        Assert.False(File.Exists(Path.Combine(_apiHostRoot, "should_not_exist.txt")));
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

    private async Task<HttpResponseMessage> SendSignedAsync(
        HttpMethod method,
        string pathAndQuery,
        byte[] body,
        string contentType,
        Guid deviceId,
        ECDsa key)
    {
        var timestamp = DateTimeOffset.UtcNow.ToString("O");
        var nonce = Guid.NewGuid().ToString("N");
        var canonical = AuthHeaders.BuildCanonicalPayload(method.Method, pathAndQuery, timestamp, nonce, body);
        var signature = Convert.ToBase64String(key.SignData(canonical, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence));

        var req = new HttpRequestMessage(method, pathAndQuery);
        req.Headers.Add(AuthHeaders.DeviceId, deviceId.ToString("D"));
        req.Headers.Add(AuthHeaders.Timestamp, timestamp);
        req.Headers.Add(AuthHeaders.Nonce, nonce);
        req.Headers.Add(AuthHeaders.Signature, signature);
        if (method != HttpMethod.Get)
        {
            req.Content = new ByteArrayContent(body);
            req.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(contentType);
        }

        return await _client.SendAsync(req);
    }
}
