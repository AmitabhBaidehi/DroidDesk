using System.ComponentModel.DataAnnotations;

namespace DroidDesk.Contracts.v1;

/// <summary>
/// Sandboxed file request using a configured root alias and relative path.
/// Arbitrary filesystem paths are rejected.
/// </summary>
public sealed record FileLocationRequest
{
    [Required]
    public required Guid SessionId { get; init; }

    /// <summary>Configured sandbox root alias (e.g., "user_documents", "shared_drop").</summary>
    [Required]
    [StringLength(64, MinimumLength = 1)]
    public required string RootAlias { get; init; }

    /// <summary>Relative path within the sandbox root (must not contain '..' or root prefixes).</summary>
    [Required]
    [StringLength(1024)]
    public required string RelativePath { get; init; }
}

/// <summary>
/// Metadata for a file or directory entry.
/// </summary>
public sealed record FileEntryDto
{
    public required string Name { get; init; }
    public string RelativePath { get; init; } = string.Empty;
    public required bool IsDirectory { get; init; }
    public required long SizeBytes { get; init; }
    public required DateTimeOffset LastModifiedUtc { get; init; }
}

/// <summary>
/// Configured permitted sandbox root aliases exposed to Android clients.
/// Absolute filesystem paths are never returned.
/// </summary>
public sealed record FileRootsResponse
{
    public required IReadOnlyList<string> Roots { get; init; }
    public required long MaxUploadBytes { get; init; }
    public required int ChunkSizeBytes { get; init; }
}

/// <summary>
/// Request to create a directory inside a sandboxed root.
/// </summary>
public sealed record CreateDirectoryRequest
{
    [Required]
    public required FileLocationRequest Target { get; init; }
}

/// <summary>
/// Request to rename or move a file/directory within the same sandboxed root.
/// </summary>
public sealed record RenameFileRequest
{
    [Required]
    public required FileLocationRequest Source { get; init; }

    [Required]
    [StringLength(255, MinimumLength = 1)]
    public required string NewName { get; init; }

    public bool Overwrite { get; init; }
}

/// <summary>
/// Request to delete a file or directory inside a sandboxed root.
/// </summary>
public sealed record DeleteFileRequest
{
    [Required]
    public required FileLocationRequest Target { get; init; }

    public bool Recursive { get; init; }
}

/// <summary>
/// Result of a completed file upload or mutation operation.
/// </summary>
public sealed record FileTransferResultDto
{
    public required string RootAlias { get; init; }
    public required string RelativePath { get; init; }
    public required long SizeBytes { get; init; }
    public required string Sha256Hex { get; init; }
    public required DateTimeOffset LastModifiedUtc { get; init; }
}

/// <summary>
/// Directory listing response.
/// </summary>
public sealed record DirectoryListingResponse
{
    public required string RootAlias { get; init; }
    public required string RelativePath { get; init; }
    public required IReadOnlyList<FileEntryDto> Entries { get; init; }
}

/// <summary>
/// Request to initiate a file upload into a sandboxed root.
/// </summary>
public sealed record FileUploadRequest
{
    [Required]
    public required FileLocationRequest Target { get; init; }

    [Range(0, 1073741824)]
    public required long ContentLengthBytes { get; init; }

    /// <summary>Expected SHA-256 hex digest for integrity verification.</summary>
    [Required]
    [StringLength(64, MinimumLength = 64)]
    public required string Sha256Hex { get; init; }
}
