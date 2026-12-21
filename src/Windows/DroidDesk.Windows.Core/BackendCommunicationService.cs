using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using Microsoft.Extensions.Logging;

namespace DroidDesk.Windows.Core;

/// <summary>
/// Handles authenticated HTTPS communication with the DroidDesk Control Plane
/// using ECDSA P-256 request signing, correlation IDs, and exponential backoff with jitter.
/// </summary>
public sealed class BackendCommunicationService
{
    private readonly HttpClient _httpClient;
    private readonly WindowsDeviceIdentityService _identityService;
    private readonly ILogger<BackendCommunicationService> _logger;

    public BackendCommunicationService(
        HttpClient httpClient,
        WindowsDeviceIdentityService identityService,
        ILogger<BackendCommunicationService> logger)
    {
        _httpClient = httpClient;
        _identityService = identityService;
        _logger = logger;
    }

    public async Task<RegisterDeviceResponse> RegisterAsync(
        RegisterDeviceRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await SendWithRetryAsync(
            HttpMethod.Post,
            $"/{ApiVersions.RoutePrefix}/devices/register",
            request,
            signRequest: false,
            cancellationToken);

        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<RegisterDeviceResponse>(cancellationToken: cancellationToken))!;
    }

    public async Task<DeviceHeartbeatResponse> SendHeartbeatAsync(
        DeviceHeartbeatRequest request,
        CancellationToken cancellationToken = default)
    {
        var response = await SendWithRetryAsync(
            HttpMethod.Post,
            $"/{ApiVersions.RoutePrefix}/devices/heartbeat",
            request,
            signRequest: true,
            cancellationToken);

        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<DeviceHeartbeatResponse>(cancellationToken: cancellationToken))!;
    }

    public async Task<CreatePairingChallengeResponse> CreatePairingChallengeAsync(
        int ttlSeconds = 180,
        CancellationToken cancellationToken = default)
    {
        var response = await SendWithRetryAsync(
            HttpMethod.Post,
            $"/{ApiVersions.RoutePrefix}/devices/pair/challenge",
            new CreatePairingChallengeRequest { TtlSeconds = ttlSeconds },
            signRequest: true,
            cancellationToken);

        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<CreatePairingChallengeResponse>(cancellationToken: cancellationToken))!;
    }

    public async Task<PendingPairingDto?> GetPendingPairingAsync(CancellationToken cancellationToken = default)
    {
        var response = await SendWithRetryAsync<object?>(HttpMethod.Get, "/api/v1/devices/pair/pending", null, signRequest: true, cancellationToken);
        if (response.StatusCode == System.Net.HttpStatusCode.NoContent)
        {
            return null;
        }
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<PendingPairingDto>(cancellationToken: cancellationToken);
    }

    public async Task<ApprovePairingResponse> ApprovePairingAsync(
        Guid pairingSessionId,
        bool approved,
        CancellationToken cancellationToken = default)
    {
        var sigBytes = _identityService.SignData(System.Text.Encoding.UTF8.GetBytes(pairingSessionId.ToString("D")));
        var response = await SendWithRetryAsync(
            HttpMethod.Post,
            $"/{ApiVersions.RoutePrefix}/devices/pair/approve",
            new ApprovePairingRequest
            {
                PairingSessionId = pairingSessionId,
                Approved = approved,
                TargetSignatureBase64 = Convert.ToBase64String(sigBytes)
            },
            signRequest: true,
            cancellationToken);

        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<ApprovePairingResponse>(cancellationToken: cancellationToken))!;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync<T>(
        HttpMethod method,
        string pathAndQuery,
        T payload,
        bool signRequest,
        CancellationToken cancellationToken)
    {
        const int maxAttempts = 3;
        var hasBody = method != HttpMethod.Get && method != HttpMethod.Head && method != HttpMethod.Delete;
        var jsonBytes = hasBody ? JsonSerializer.SerializeToUtf8Bytes(payload) : Array.Empty<byte>();

        for (var attempt = 1; attempt <= maxAttempts; attempt++)
        {
            using var msg = new HttpRequestMessage(method, pathAndQuery);
            if (hasBody)
            {
                msg.Content = new ByteArrayContent(jsonBytes);
                msg.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
            }
            msg.Headers.Add(AuthHeaders.CorrelationId, Guid.NewGuid().ToString("N"));

            if (signRequest)
            {
                var deviceId = _identityService.GetDeviceId()
                    ?? throw new InvalidOperationException("Device is not registered.");
                var timestamp = DateTimeOffset.UtcNow.ToString("O");
                var nonce = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                var canonical = AuthHeaders.BuildCanonicalPayload(method.Method, pathAndQuery, timestamp, nonce, jsonBytes);
                var sig = Convert.ToBase64String(_identityService.SignData(canonical));

                msg.Headers.Add(AuthHeaders.DeviceId, deviceId.ToString("D"));
                msg.Headers.Add(AuthHeaders.Timestamp, timestamp);
                msg.Headers.Add(AuthHeaders.Nonce, nonce);
                msg.Headers.Add(AuthHeaders.Signature, sig);
            }

            try
            {
                var response = await _httpClient.SendAsync(msg, cancellationToken);
                if ((int)response.StatusCode < 500 || attempt == maxAttempts)
                {
                    return response;
                }
            }
            catch (HttpRequestException ex) when (attempt < maxAttempts)
            {
                _logger.LogWarning(ex, "Backend request {Path} failed on attempt {Attempt}", pathAndQuery, attempt);
            }

            var jitterMs = RandomNumberGenerator.GetInt32(50, 250);
            var delay = TimeSpan.FromMilliseconds(Math.Pow(2, attempt) * 250 + jitterMs);
            await Task.Delay(delay, cancellationToken);
        }

        throw new HttpRequestException($"Failed to reach backend after {maxAttempts} attempts.");
    }
}

public sealed record PendingPairingDto(Guid PairingSessionId, Guid? InitiatingDeviceId, DateTimeOffset ExpiresAtUtc);
