using System.Security.Cryptography;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Contracts;

namespace DroidDesk.Windows.Files;

/// <summary>
/// Hardened sandboxed file service that resolves paths strictly within configured root aliases,
/// blocks traversal and reparse-point escapes, and streams uploads/downloads safely.
/// </summary>
public sealed class SandboxedFileService : ISandboxedFileService
{
    public const long DefaultMaxUploadBytes = 100L * 1024L * 1024L; // 100 MiB
    public const int DefaultChunkSizeBytes = 64 * 1024; // 64 KiB
    private const string TempFilePrefix = ".droiddesk-tmp-";

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    private readonly IReadOnlyDictionary<string, string> _rootAliases;

    public long MaxUploadBytes { get; }
    public int ChunkSizeBytes { get; }

    public SandboxedFileService(
        IReadOnlyDictionary<string, string> rootAliases,
        long maxUploadBytes = DefaultMaxUploadBytes,
        int chunkSizeBytes = DefaultChunkSizeBytes)
    {
        _rootAliases = rootAliases ?? throw new ArgumentNullException(nameof(rootAliases));
        if (maxUploadBytes <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxUploadBytes), "Max upload size must be positive.");
        }
        if (chunkSizeBytes < 4096 || chunkSizeBytes > 8 * 1024 * 1024)
        {
            throw new ArgumentOutOfRangeException(nameof(chunkSizeBytes), "Chunk size must be between 4 KiB and 8 MiB.");
        }
        MaxUploadBytes = maxUploadBytes;
        ChunkSizeBytes = chunkSizeBytes;
    }

    public IReadOnlyList<string> GetRootAliases() =>
        _rootAliases.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase).ToList();

    public Task<DirectoryListingResponse> ListDirectoryAsync(FileLocationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (fullPath, normalizedRel, normalizedRoot) = ResolveSafePathInternal(request.RootAlias, request.RelativePath);
        if (!Directory.Exists(fullPath))
        {
            throw new DirectoryNotFoundException("Target directory does not exist.");
        }

        var entries = new List<FileEntryDto>();
        foreach (var info in new DirectoryInfo(fullPath).EnumerateFileSystemInfos())
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Hide temporary staging files and reparse points (symlinks/junctions).
            if (info.Name.StartsWith(TempFilePrefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            var entryRel = string.IsNullOrEmpty(normalizedRel)
                ? info.Name
                : $"{normalizedRel}/{info.Name}";

            // Defense in depth: ensure resolved entry stays inside root.
            var entryFull = Path.GetFullPath(info.FullName);
            if (!entryFull.StartsWith(normalizedRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            entries.Add(new FileEntryDto
            {
                Name = info.Name,
                RelativePath = entryRel,
                IsDirectory = info is DirectoryInfo,
                SizeBytes = info is FileInfo file ? file.Length : 0,
                LastModifiedUtc = info.LastWriteTimeUtc
            });
        }

        var ordered = entries
            .OrderByDescending(e => e.IsDirectory)
            .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Task.FromResult(new DirectoryListingResponse
        {
            RootAlias = request.RootAlias,
            RelativePath = normalizedRel,
            Entries = ordered
        });
    }

    public Task<FileEntryDto> GetMetadataAsync(FileLocationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (fullPath, normalizedRel, _) = ResolveSafePathInternal(request.RootAlias, request.RelativePath);

        if (Directory.Exists(fullPath))
        {
            var dir = new DirectoryInfo(fullPath);
            return Task.FromResult(new FileEntryDto
            {
                Name = string.IsNullOrEmpty(normalizedRel) ? request.RootAlias : dir.Name,
                RelativePath = normalizedRel,
                IsDirectory = true,
                SizeBytes = 0,
                LastModifiedUtc = dir.LastWriteTimeUtc
            });
        }

        if (File.Exists(fullPath))
        {
            var file = new FileInfo(fullPath);
            return Task.FromResult(new FileEntryDto
            {
                Name = file.Name,
                RelativePath = normalizedRel,
                IsDirectory = false,
                SizeBytes = file.Length,
                LastModifiedUtc = file.LastWriteTimeUtc
            });
        }

        throw new FileNotFoundException("Target file or directory does not exist.");
    }

    public Task<FileEntryDto> CreateDirectoryAsync(FileLocationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (fullPath, normalizedRel, _) = ResolveSafePathInternal(request.RootAlias, request.RelativePath);
        if (string.IsNullOrEmpty(normalizedRel))
        {
            throw new ArgumentException("Directory name is required.");
        }
        if (Directory.Exists(fullPath) || File.Exists(fullPath))
        {
            throw new InvalidOperationException("A file or directory with that name already exists.");
        }

        var info = Directory.CreateDirectory(fullPath);
        return Task.FromResult(new FileEntryDto
        {
            Name = info.Name,
            RelativePath = normalizedRel,
            IsDirectory = true,
            SizeBytes = 0,
            LastModifiedUtc = info.LastWriteTimeUtc
        });
    }

    public Task<FileEntryDto> RenameAsync(RenameFileRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        ValidateSegmentName(request.NewName);

        var (sourceFull, sourceRel, _) = ResolveSafePathInternal(request.Source.RootAlias, request.Source.RelativePath);
        if (string.IsNullOrEmpty(sourceRel))
        {
            throw new UnauthorizedAccessException("Cannot rename sandbox root directory.");
        }

        var parentRel = GetParentRelativePath(sourceRel);
        var destRel = string.IsNullOrEmpty(parentRel) ? request.NewName : $"{parentRel}/{request.NewName}";
        var (destFull, normalizedDestRel, _) = ResolveSafePathInternal(request.Source.RootAlias, destRel);

        if (string.Equals(sourceFull, destFull, StringComparison.OrdinalIgnoreCase))
        {
            return GetMetadataAsync(request.Source, cancellationToken);
        }

        if (File.Exists(sourceFull))
        {
            if (Directory.Exists(destFull))
            {
                throw new InvalidOperationException("Destination name already exists as a directory.");
            }
            if (File.Exists(destFull) && !request.Overwrite)
            {
                throw new InvalidOperationException("A file with the target name already exists.");
            }
            File.Move(sourceFull, destFull, request.Overwrite);
            var info = new FileInfo(destFull);
            return Task.FromResult(new FileEntryDto
            {
                Name = info.Name,
                RelativePath = normalizedDestRel,
                IsDirectory = false,
                SizeBytes = info.Length,
                LastModifiedUtc = info.LastWriteTimeUtc
            });
        }

        if (Directory.Exists(sourceFull))
        {
            if (File.Exists(destFull) || Directory.Exists(destFull))
            {
                throw new InvalidOperationException("A file or directory with the target name already exists.");
            }
            Directory.Move(sourceFull, destFull);
            var info = new DirectoryInfo(destFull);
            return Task.FromResult(new FileEntryDto
            {
                Name = info.Name,
                RelativePath = normalizedDestRel,
                IsDirectory = true,
                SizeBytes = 0,
                LastModifiedUtc = info.LastWriteTimeUtc
            });
        }

        throw new FileNotFoundException("Source file or directory does not exist.");
    }

    public Task<Stream> OpenReadAsync(FileLocationRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (fullPath, normalizedRel, _) = ResolveSafePathInternal(request.RootAlias, request.RelativePath);
        if (string.IsNullOrEmpty(normalizedRel) || !File.Exists(fullPath))
        {
            throw new FileNotFoundException("Target file does not exist.");
        }

        Stream stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            bufferSize: ChunkSizeBytes,
            useAsync: true);
        return Task.FromResult(stream);
    }

    public async Task<FileTransferResultDto> UploadStreamAsync(
        FileLocationRequest target,
        Stream content,
        bool overwrite,
        string? expectedSha256Hex = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(content);

        var (fullPath, normalizedRel, _) = ResolveSafePathInternal(target.RootAlias, target.RelativePath);
        if (string.IsNullOrEmpty(normalizedRel))
        {
            throw new ArgumentException("Target file path is required.");
        }

        if (!string.IsNullOrWhiteSpace(expectedSha256Hex) && expectedSha256Hex.Trim().Length != 64)
        {
            throw new ArgumentException("Expected SHA-256 hex digest must be 64 characters.");
        }

        var parentDir = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir))
        {
            throw new DirectoryNotFoundException("Target parent directory does not exist.");
        }

        if (Directory.Exists(fullPath))
        {
            throw new InvalidOperationException("Target path is an existing directory.");
        }

        if (File.Exists(fullPath) && !overwrite)
        {
            throw new InvalidOperationException("File already exists and overwrite is disabled.");
        }

        var tempPath = Path.Combine(parentDir, $"{TempFilePrefix}{Guid.NewGuid():N}");
        long totalBytes = 0;
        string actualSha256;

        try
        {
            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[ChunkSizeBytes];

            await using (var tempStream = new FileStream(
                tempPath,
                FileMode.CreateNew,
                FileAccess.Write,
                FileShare.None,
                bufferSize: ChunkSizeBytes,
                useAsync: true))
            {
                int bytesRead;
                while ((bytesRead = await content.ReadAsync(buffer.AsMemory(0, buffer.Length), cancellationToken)) > 0)
                {
                    totalBytes += bytesRead;
                    if (totalBytes > MaxUploadBytes)
                    {
                        throw new InvalidDataException($"Upload exceeds maximum allowed size of {MaxUploadBytes} bytes.");
                    }

                    sha.AppendData(buffer, 0, bytesRead);
                    await tempStream.WriteAsync(buffer.AsMemory(0, bytesRead), cancellationToken);
                }

                await tempStream.FlushAsync(cancellationToken);
            }

            actualSha256 = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant();
            if (!string.IsNullOrWhiteSpace(expectedSha256Hex) &&
                !string.Equals(actualSha256, expectedSha256Hex.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("Uploaded file SHA-256 checksum does not match expected digest.");
            }

            // Re-check overwrite & reparse points immediately before atomic finalize.
            if (File.Exists(fullPath) && !overwrite)
            {
                throw new InvalidOperationException("File already exists and overwrite is disabled.");
            }
            ResolveSafePathInternal(target.RootAlias, target.RelativePath);

            File.Move(tempPath, fullPath, overwrite);
            var finalInfo = new FileInfo(fullPath);

            return new FileTransferResultDto
            {
                RootAlias = target.RootAlias,
                RelativePath = normalizedRel,
                SizeBytes = finalInfo.Length,
                Sha256Hex = actualSha256,
                LastModifiedUtc = finalInfo.LastWriteTimeUtc
            };
        }
        catch
        {
            TryDeleteQuietly(tempPath);
            throw;
        }
    }

    public Task DeleteFileAsync(FileLocationRequest request, CancellationToken cancellationToken = default)
    {
        return DeleteAsync(new DeleteFileRequest { Target = request, Recursive = false }, cancellationToken);
    }

    public Task DeleteAsync(DeleteFileRequest request, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);

        var (fullPath, normalizedRel, _) = ResolveSafePathInternal(request.Target.RootAlias, request.Target.RelativePath);
        if (string.IsNullOrEmpty(normalizedRel))
        {
            throw new UnauthorizedAccessException("Cannot delete sandbox root directory.");
        }

        if (File.Exists(fullPath))
        {
            File.Delete(fullPath);
            return Task.CompletedTask;
        }

        if (Directory.Exists(fullPath))
        {
            Directory.Delete(fullPath, request.Recursive);
            return Task.CompletedTask;
        }

        throw new FileNotFoundException("Target file or directory does not exist.");
    }

    /// <summary>
    /// Resolves a relative path against a configured root alias and rejects traversal,
    /// invalid names, and symlink/junction/reparse-point escapes.
    /// </summary>
    public string ResolveSafePath(string rootAlias, string relativePath)
    {
        return ResolveSafePathInternal(rootAlias, relativePath).FullPath;
    }

    private (string FullPath, string NormalizedRelativePath, string NormalizedRoot) ResolveSafePathInternal(
        string rootAlias,
        string relativePath)
    {
        if (string.IsNullOrWhiteSpace(rootAlias) || !_rootAliases.TryGetValue(rootAlias, out var rootPath))
        {
            throw new UnauthorizedAccessException("Unknown or unauthorized root alias.");
        }

        var normalizedRoot = Path.GetFullPath(rootPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var normalizedRootWithSep = normalizedRoot + Path.DirectorySeparatorChar;

        if (Directory.Exists(normalizedRoot) &&
            (File.GetAttributes(normalizedRoot) & FileAttributes.ReparsePoint) != 0)
        {
            throw new UnauthorizedAccessException("Sandbox root cannot be a symlink or reparse point.");
        }

        var sanitizedInput = relativePath ?? string.Empty;
        if (sanitizedInput.IndexOf('\0') >= 0)
        {
            throw new UnauthorizedAccessException("Invalid null character in path.");
        }

        // Reject percent-encoded traversal or separator tricks.
        if (sanitizedInput.Contains("%2e", StringComparison.OrdinalIgnoreCase) ||
            sanitizedInput.Contains("%2f", StringComparison.OrdinalIgnoreCase) ||
            sanitizedInput.Contains("%5c", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Encoded path traversal characters are not permitted.");
        }

        if (Path.IsPathRooted(sanitizedInput) ||
            sanitizedInput.StartsWith('/') ||
            sanitizedInput.StartsWith('\\'))
        {
            throw new UnauthorizedAccessException("Absolute paths are not permitted.");
        }

        var rawSegments = sanitizedInput
            .Replace('\\', '/')
            .Split('/', StringSplitOptions.RemoveEmptyEntries);

        var validatedSegments = new List<string>(rawSegments.Length);
        foreach (var seg in rawSegments)
        {
            if (seg == "." || seg == "..")
            {
                throw new UnauthorizedAccessException("Path traversal segments are not permitted.");
            }
            ValidateSegmentName(seg);
            validatedSegments.Add(seg);
        }

        var normalizedRel = string.Join('/', validatedSegments);
        var combined = validatedSegments.Count == 0
            ? normalizedRoot
            : Path.Combine(new[] { normalizedRoot }.Concat(validatedSegments).ToArray());

        var candidate = Path.GetFullPath(combined);

        if (!string.Equals(candidate, normalizedRoot, StringComparison.OrdinalIgnoreCase) &&
            !candidate.StartsWith(normalizedRootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Path traversal outside sandbox root is prohibited.");
        }

        EnsureNoReparsePointEscape(normalizedRoot, validatedSegments);

        return (candidate, normalizedRel, normalizedRoot);
    }

    private static void EnsureNoReparsePointEscape(string normalizedRoot, IReadOnlyList<string> segments)
    {
        var current = normalizedRoot;
        foreach (var seg in segments)
        {
            current = Path.Combine(current, seg);
            if (!File.Exists(current) && !Directory.Exists(current))
            {
                break;
            }

            var attrs = File.GetAttributes(current);
            if ((attrs & FileAttributes.ReparsePoint) != 0)
            {
                throw new UnauthorizedAccessException("Access through symlinks, junctions, or reparse points is prohibited.");
            }
        }
    }

    private static void ValidateSegmentName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new ArgumentException("File or folder name cannot be empty.");
        }

        if (name == "." || name == "..")
        {
            throw new UnauthorizedAccessException("Invalid path segment name.");
        }

        if (name.Contains(':') || name.Contains('/') || name.Contains('\\') || name.IndexOf('\0') >= 0)
        {
            throw new UnauthorizedAccessException("Invalid characters in file or folder name.");
        }

        if (name.EndsWith('.') || name.EndsWith(' '))
        {
            throw new ArgumentException("File or folder name cannot end with a dot or space.");
        }

        if (name.IndexOfAny(InvalidFileNameChars) >= 0)
        {
            throw new ArgumentException("File or folder name contains invalid characters.");
        }

        var stem = name.Split('.')[0];
        if (ReservedWindowsNames.Contains(stem))
        {
            throw new UnauthorizedAccessException("Reserved Windows device names are not permitted.");
        }
    }

    private static string GetParentRelativePath(string normalizedRel)
    {
        var idx = normalizedRel.LastIndexOf('/');
        return idx <= 0 ? string.Empty : normalizedRel[..idx];
    }

    private static void TryDeleteQuietly(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // Best-effort cleanup of staging file.
        }
    }
}
