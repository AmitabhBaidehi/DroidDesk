using DroidDesk.Contracts.v1;
using DroidDesk.Server.Api.Data;
using DroidDesk.Server.Contracts;

namespace DroidDesk.Server.Api.Middleware;

/// <summary>
/// Authenticates incoming requests using ECDSA P-256 proof-of-possession headers,
/// timestamp skew checks, and persistent atomic nonce replay protection.
/// </summary>
public sealed class DeviceAuthMiddleware
{
    public const string AuthenticatedDeviceIdKey = "AuthenticatedDeviceId";
    private const int MaxSignatureLength = 512;
    private readonly RequestDelegate _next;

    public DeviceAuthMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        IDeviceAuthenticationService authService,
        IAuditLogger auditLogger,
        SqliteDbFactory dbFactory)
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (path.Equals($"/{ApiVersions.RoutePrefix}/health", StringComparison.OrdinalIgnoreCase) ||
            path.Equals($"/{ApiVersions.RoutePrefix}/health/live", StringComparison.OrdinalIgnoreCase) ||
            path.Equals($"/{ApiVersions.RoutePrefix}/health/ready", StringComparison.OrdinalIgnoreCase) ||
            path.Equals($"/{ApiVersions.RoutePrefix}/devices/register", StringComparison.OrdinalIgnoreCase) ||
            path.Equals($"/{ApiVersions.RoutePrefix}/devices/pair/resolve", StringComparison.OrdinalIgnoreCase) ||
            path.StartsWith("/openapi", StringComparison.OrdinalIgnoreCase))
        {
            await _next(context);
            return;
        }

        if (!context.Request.Headers.TryGetValue(AuthHeaders.DeviceId, out var deviceIdHeader) ||
            !Guid.TryParse(deviceIdHeader, out var deviceId) ||
            !context.Request.Headers.TryGetValue(AuthHeaders.Timestamp, out var timestampHeader) ||
            !DateTimeOffset.TryParse(timestampHeader, out var timestampUtc) ||
            !context.Request.Headers.TryGetValue(AuthHeaders.Nonce, out var nonceHeader) ||
            string.IsNullOrWhiteSpace(nonceHeader) ||
            !context.Request.Headers.TryGetValue(AuthHeaders.Signature, out var signatureHeader))
        {
            await WriteUnauthorizedAsync(context, "AUTH_MISSING_HEADERS", "Missing or invalid authentication headers.");
            return;
        }

        if (Math.Abs((DateTimeOffset.UtcNow - timestampUtc).TotalMinutes) > 5)
        {
            await auditLogger.LogEventAsync("auth.timestamp_skew", deviceId, context.TraceIdentifier,
                "Rejected request due to timestamp skew", context.RequestAborted);
            await WriteUnauthorizedAsync(context, "AUTH_TIMESTAMP_SKEW", "Request timestamp is outside the allowed window.");
            return;
        }

        var sigHeaderStr = signatureHeader.ToString();
        if (sigHeaderStr.Length > MaxSignatureLength)
        {
            await WriteUnauthorizedAsync(context, "AUTH_INVALID_SIGNATURE", "Signature exceeds maximum allowed length.");
            return;
        }

        if (!await TryConsumeNonceAsync(dbFactory, deviceId, nonceHeader.ToString(), context.RequestAborted))
        {
            await auditLogger.LogEventAsync("auth.nonce_replay", deviceId, context.TraceIdentifier,
                "Rejected replayed request nonce", context.RequestAborted);
            await WriteUnauthorizedAsync(context, "AUTH_NONCE_REPLAY", "Request nonce has already been used.");
            return;
        }

        context.Request.EnableBuffering(bufferThreshold: 64 * 1024);
        var bodyHashBytes = await System.Security.Cryptography.SHA256.HashDataAsync(context.Request.Body, context.RequestAborted);
        context.Request.Body.Position = 0;

        var pathAndQuery = context.Request.Path + context.Request.QueryString;
        var canonicalString = string.Join('\n',
            context.Request.Method.ToUpperInvariant(),
            pathAndQuery,
            timestampHeader.ToString(),
            nonceHeader.ToString(),
            Convert.ToHexString(bodyHashBytes).ToLowerInvariant());
        var canonical = System.Text.Encoding.UTF8.GetBytes(canonicalString);

        byte[] sigBytes;
        try
        {
            sigBytes = Convert.FromBase64String(signatureHeader.ToString());
        }
        catch (FormatException)
        {
            await WriteUnauthorizedAsync(context, "AUTH_INVALID_SIGNATURE", "Signature encoding is invalid.");
            return;
        }

        if (!await authService.VerifySignatureAsync(deviceId, canonical, sigBytes, context.RequestAborted))
        {
            await auditLogger.LogEventAsync("auth.failed", deviceId, context.TraceIdentifier,
                $"Authentication failed for {context.Request.Method} {path}", context.RequestAborted);
            await WriteUnauthorizedAsync(context, "AUTH_INVALID_SIGNATURE", "Device authentication failed or device is revoked.");
            return;
        }

        context.Items[AuthenticatedDeviceIdKey] = deviceId;
        await _next(context);
    }

    private static async Task<bool> TryConsumeNonceAsync(
        SqliteDbFactory dbFactory,
        Guid deviceId,
        string nonce,
        CancellationToken cancellationToken)
    {
        await using var conn = dbFactory.CreateConnection();
        await conn.OpenAsync(cancellationToken);

        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO AuthNonces (DeviceId, Nonce, ExpiresAtUtc)
            VALUES (@id, @nonce, @exp)
            """;
        cmd.Parameters.AddWithValue("@id", deviceId.ToString("D"));
        cmd.Parameters.AddWithValue("@nonce", nonce);
        cmd.Parameters.AddWithValue("@exp", DateTimeOffset.UtcNow.AddMinutes(10).ToString("O"));
        var rows = await cmd.ExecuteNonQueryAsync(cancellationToken);
        return rows == 1;
    }

    private static Task WriteUnauthorizedAsync(HttpContext context, string code, string message)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return context.Response.WriteAsJsonAsync(new ApiErrorResponse
        {
            Code = code,
            Message = message,
            StatusCode = StatusCodes.Status401Unauthorized,
            CorrelationId = context.TraceIdentifier,
            RequestId = context.TraceIdentifier
        });
    }
}
