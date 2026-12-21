using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace DroidDesk.Integration.Tests;

public sealed class Phase2SessionTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly HttpClient _client;

    public Phase2SessionTests(WebApplicationFactory<Program> factory)
    {
        _client = factory.CreateClient();
    }

    [Fact]
    public async Task CreateSession_EnforcesSingleActiveSessionAndTerminatesCleanly()
    {
        using var winKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var androidKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);

        var winReg = await RegisterAsync("P2-WIN-01", DeviceRole.WindowsAgent, winKey);
        var androidReg = await RegisterAsync("P2-ANDROID-01", DeviceRole.AndroidClient, androidKey);

        // Pair devices
        var chResp = await SendSignedAsync(HttpMethod.Post, "/api/v1/devices/pair/challenge",
            new CreatePairingChallengeRequest { TtlSeconds = 120 }, winReg.DeviceId, winKey);
        var ch = (await chResp.Content.ReadFromJsonAsync<CreatePairingChallengeResponse>())!;

        var initSig = androidKey.SignData(Encoding.UTF8.GetBytes(ch.ChallengeToken), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        var pairResp = await SendSignedAsync(HttpMethod.Post, "/api/v1/devices/pair",
            new InitiatePairingRequest { TargetDeviceId = winReg.DeviceId, ChallengeToken = ch.ChallengeToken, InitiatorSignatureBase64 = Convert.ToBase64String(initSig) },
            androidReg.DeviceId, androidKey);
        var pair = (await pairResp.Content.ReadFromJsonAsync<InitiatePairingResponse>())!;

        var appSig = winKey.SignData(Encoding.UTF8.GetBytes(pair.PairingSessionId.ToString("D")), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        await SendSignedAsync(HttpMethod.Post, "/api/v1/devices/pair/approve",
            new ApprovePairingRequest { PairingSessionId = pair.PairingSessionId, Approved = true, TargetSignatureBase64 = Convert.ToBase64String(appSig) },
            winReg.DeviceId, winKey);

        // Create first session -> 201 Created
        var s1Resp = await SendSignedAsync(HttpMethod.Post, "/api/v1/sessions",
            new CreateSessionRequest { TargetWindowsDeviceId = winReg.DeviceId, RequestedCapabilities = ["desktop"] },
            androidReg.DeviceId, androidKey);
        Assert.Equal(HttpStatusCode.Created, s1Resp.StatusCode);
        var s1 = (await s1Resp.Content.ReadFromJsonAsync<CreateSessionResponse>())!;

        // Second concurrent session -> 409 Conflict
        var s2Resp = await SendSignedAsync(HttpMethod.Post, "/api/v1/sessions",
            new CreateSessionRequest { TargetWindowsDeviceId = winReg.DeviceId, RequestedCapabilities = ["desktop"] },
            androidReg.DeviceId, androidKey);
        Assert.Equal(HttpStatusCode.Conflict, s2Resp.StatusCode);

        // Terminate session -> 204 NoContent
        var delResp = await SendSignedAsync<object?>(HttpMethod.Delete, $"/api/v1/sessions/{s1.SessionId}",
            null, androidReg.DeviceId, androidKey);
        Assert.Equal(HttpStatusCode.NoContent, delResp.StatusCode);
    }

    private async Task<RegisterDeviceResponse> RegisterAsync(string name, DeviceRole role, ECDsa key)
    {
        var resp = await _client.PostAsJsonAsync("/api/v1/devices/register", new RegisterDeviceRequest
        {
            DeviceName = name,
            Role = role,
            PublicKeyBase64 = Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()),
            PlatformInfo = "Test"
        });
        return (await resp.Content.ReadFromJsonAsync<RegisterDeviceResponse>())!;
    }

    private async Task<HttpResponseMessage> SendSignedAsync<T>(HttpMethod method, string pathAndQuery, T? payload, Guid deviceId, ECDsa key)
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
}
