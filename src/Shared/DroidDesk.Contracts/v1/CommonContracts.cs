using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// API versioning constants for DroidDesk v1 contracts.
/// </summary>
public static class ApiVersions
{
    public const string V1 = "1.0";
    public const string RoutePrefix = "api/v1";
}

/// <summary>
/// Standard request metadata carried across control-plane calls for tracing and auditing.
/// </summary>
public sealed record RequestMetadata
{
    /// <summary>Unique identifier for this individual request.</summary>
    [Required]
    public required string RequestId { get; init; }

    /// <summary>Correlation identifier linking related requests across services.</summary>
    [Required]
    public required string CorrelationId { get; init; }

    /// <summary>UTC timestamp when the request was created.</summary>
    public DateTimeOffset TimestampUtc { get; init; } = DateTimeOffset.UtcNow;

    /// <summary>Contract version used by the caller.</summary>
    [Required]
    public string ApiVersion { get; init; } = ApiVersions.V1;
}

/// <summary>
/// Standardized RFC 7807-inspired error response for all DroidDesk APIs.
/// </summary>
public sealed record ApiErrorResponse
{
    /// <summary>Machine-readable error code (e.g., DEVICE_REVOKED, INVALID_PATH).</summary>
    [Required]
    public required string Code { get; init; }

    /// <summary>Human-readable summary of the error.</summary>
    [Required]
    public required string Message { get; init; }

    /// <summary>HTTP status code.</summary>
    public int StatusCode { get; init; }

    /// <summary>Correlation ID for log lookup.</summary>
    public string? CorrelationId { get; init; }

    /// <summary>Request ID of the failed request.</summary>
    public string? RequestId { get; init; }

    /// <summary>Optional field-level validation errors.</summary>
    public IReadOnlyDictionary<string, string[]>? ValidationErrors { get; init; }
}
