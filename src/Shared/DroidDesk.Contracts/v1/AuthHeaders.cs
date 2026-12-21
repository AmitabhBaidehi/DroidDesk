using System.Security.Cryptography;
using System.Text;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Standard HTTP headers and canonical payload builder for ECDSA P-256 proof-of-possession authentication.
/// </summary>
public static class AuthHeaders
{
    public const string DeviceId = "X-DroidDesk-DeviceId";
    public const string Timestamp = "X-DroidDesk-Timestamp";
    public const string Nonce = "X-DroidDesk-Nonce";
    public const string Signature = "X-DroidDesk-Signature";
    public const string CorrelationId = "X-Correlation-ID";

    /// <summary>
    /// Builds the canonical string to sign for every authenticated HTTP request:
    /// METHOD\nPATH_AND_QUERY\nTIMESTAMP_UTC\nNONCE\nBODY_SHA256_HEX
    /// </summary>
    public static byte[] BuildCanonicalPayload(
        string method,
        string pathAndQuery,
        string timestampUtc,
        string nonce,
        ReadOnlySpan<byte> bodyBytes)
    {
        var bodyHashHex = Convert.ToHexString(SHA256.HashData(bodyBytes)).ToLowerInvariant();
        var canonical = $"{method.ToUpperInvariant()}\n{pathAndQuery}\n{timestampUtc}\n{nonce}\n{bodyHashHex}";
        return Encoding.UTF8.GetBytes(canonical);
    }
}
