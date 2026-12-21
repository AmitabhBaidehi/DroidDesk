# Security Policy

## Reporting a Vulnerability

DroidDesk is a security-first remote PC management platform. If you discover a security vulnerability, please **do not** open a public GitHub issue.

Instead, report it privately to the maintainers with:
- A description of the vulnerability and its potential impact.
- Steps to reproduce or a minimal proof of concept.
- Any suggested mitigations.

## Security Principles

1. **Zero-Trust Transport & Application Auth**: A successful WireGuard tunnel or TLS 1.3 connection never grants application-level authorization on its own. Mutual device authentication and explicit authorization checks are required for every request.
2. **No Custom Cryptography**: All cryptographic operations use established platform libraries (.NET `System.Security.Cryptography`, Windows DPAPI, Android Keystore).
3. **Least Privilege**: The Windows Agent runs with minimal privileges and isolates interactive desktop access from Session 0.
4. **No Unrestricted Execution or Filesystem Access**: PowerShell and filesystem APIs are strictly scoped to allowlisted/authorized operations and sandboxed roots.
5. **No Plaintext Secrets**: Private keys and tokens are never stored in SQLite or configuration files in plaintext.
