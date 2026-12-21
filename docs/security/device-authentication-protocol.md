# Device Authentication Protocol (Phase 1)

Every authenticated HTTP request to `DroidDesk.Server.Api` must include:
- `X-DroidDesk-DeviceId`: Registered device UUID.
- `X-DroidDesk-Timestamp`: UTC ISO-8601 timestamp (rejected if skew > ±5 minutes).
- `X-DroidDesk-Nonce`: Cryptographically random per-request nonce (rejected on replay).
- `X-DroidDesk-Signature`: Base64-encoded ECDSA P-256 (`SHA256withECDSA` / RFC 3279 DER) signature over:

```text
{METHOD}\n{PATH_AND_QUERY}\n{TIMESTAMP_UTC}\n{NONCE}\n{BODY_SHA256_HEX}
```

Revoked devices (`DeviceStatus.Revoked`) are immediately rejected with `401 Unauthorized`.
