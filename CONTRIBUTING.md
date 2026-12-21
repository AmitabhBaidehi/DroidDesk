# Contributing to DroidDesk

Thank you for your interest in contributing to DroidDesk!

## Development Standards

- **C# / .NET 10**:
  - Nullable reference types are enabled (`<Nullable>enable</Nullable>`).
  - File-scoped namespaces and explicit braces are enforced via `.editorconfig`.
  - Public interfaces and DTOs must include XML documentation comments.
  - Platform-specific Windows APIs must be isolated behind interfaces in `DroidDesk.Windows.Contracts`.
- **Android / Kotlin**:
  - Follow Kotlin coding conventions and MVVM architecture with Coroutines and Flow.
  - Use Android Keystore for private key storage.
- **Security**:
  - Never commit secrets, keys, tokens, or `.pfx`/`.jks` files.
  - Never introduce unrestricted command execution or arbitrary path traversal.

## Verification Before Submitting

```powershell
dotnet restore
dotnet build
dotnet test
```

For Android:
```powershell
cd src/Android/DroidDesk.Android
./gradlew lint testDebugUnitTest
```
