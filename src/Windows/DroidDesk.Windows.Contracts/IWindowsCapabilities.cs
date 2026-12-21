using DroidDesk.Contracts.v1;

namespace DroidDesk.Windows.Contracts;

/// <summary>
/// Protects and retrieves sensitive local secrets (e.g., device private key, pairing tokens)
/// using Windows DPAPI.
/// </summary>
public interface ISecretStore
{
    Task StoreSecretAsync(string key, ReadOnlyMemory<byte> plaintext, CancellationToken cancellationToken = default);
    Task<byte[]?> RetrieveSecretAsync(string key, CancellationToken cancellationToken = default);
    Task DeleteSecretAsync(string key, CancellationToken cancellationToken = default);
}

/// <summary>
/// Collects CPU, memory, disk, and process telemetry without requiring elevated privileges.
/// </summary>
public interface ISystemMonitor
{
    Task<SystemSummaryDto> GetSystemSummaryAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ProcessInfoDto>> GetProcessesAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Executes only allowlisted, policy-validated commands. Arbitrary PowerShell execution is prohibited.
/// </summary>
public interface IAllowlistedCommandExecutor
{
    bool IsCommandAllowed(string commandKey);
    Task<CommandStatusDto> ExecuteAsync(ExecuteCommandRequest request, CancellationToken cancellationToken = default);
    Task<bool> CancelAsync(Guid commandId, CancellationToken cancellationToken = default);
}

/// <summary>
/// Provides sandboxed file operations scoped to configured root aliases.
/// </summary>
public interface ISandboxedFileService
{
    IReadOnlyList<string> GetRootAliases();
    long MaxUploadBytes { get; }
    int ChunkSizeBytes { get; }
    Task<DirectoryListingResponse> ListDirectoryAsync(FileLocationRequest request, CancellationToken cancellationToken = default);
    Task<FileEntryDto> GetMetadataAsync(FileLocationRequest request, CancellationToken cancellationToken = default);
    Task<FileEntryDto> CreateDirectoryAsync(FileLocationRequest request, CancellationToken cancellationToken = default);
    Task<FileEntryDto> RenameAsync(RenameFileRequest request, CancellationToken cancellationToken = default);
    Task<Stream> OpenReadAsync(FileLocationRequest request, CancellationToken cancellationToken = default);
    Task<FileTransferResultDto> UploadStreamAsync(FileLocationRequest target, Stream content, bool overwrite, string? expectedSha256Hex = null, CancellationToken cancellationToken = default);
    Task DeleteFileAsync(FileLocationRequest request, CancellationToken cancellationToken = default);
    Task DeleteAsync(DeleteFileRequest request, CancellationToken cancellationToken = default);
}

/// <summary>
/// Isolates Session 0 Windows Service from interactive user-session desktop capture and input.
/// </summary>
public interface ISessionBroker
{
    Task<bool> IsInteractiveSessionAvailableAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Desktop screen capture abstraction (Phase 0 stub; implemented in a later phase).
/// </summary>
public interface IScreenCaptureProvider
{
    bool IsSupported { get; }
}

/// <summary>
/// Mouse and keyboard input injection abstraction (Phase 0 stub; implemented in a later phase).
/// </summary>
public interface IInputInjector
{
    bool IsSupported { get; }
}
