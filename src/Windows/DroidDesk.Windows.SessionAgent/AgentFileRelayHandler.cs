using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.Json;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Files;

namespace DroidDesk.Windows.SessionAgent;

/// <summary>
/// Executes authenticated, correlated file-operation relay requests on the paired Windows PC
/// strictly through <see cref="SandboxedFileService"/> with bounded chunk streaming,
/// SHA-256 verification, replay protection, and temp-file cleanup on cancel/disconnect.
/// </summary>
public sealed class AgentFileRelayHandler : IDisposable
{
    public const int MaxChunkBytes = 64 * 1024;
    public const int MaxConcurrentUploads = 4;
    public const int MaxConcurrentDownloads = 4;
    private const string TempFilePrefix = ".droiddesk-relay-tmp-";

    private sealed class ActiveUpload : IDisposable
    {
        public required Guid TransferId { get; init; }
        public required Guid CallerDeviceId { get; init; }
        public required Guid SessionId { get; init; }
        public required FileLocationRequest Target { get; init; }
        public required bool Overwrite { get; init; }
        public required string TempPath { get; init; }
        public required string FinalPath { get; init; }
        public required FileStream Stream { get; init; }
        public required IncrementalHash Hash { get; init; }
        public string? ExpectedSha256Hex { get; init; }
        public long BytesWritten { get; set; }
        public int NextChunkIndex { get; set; }

        public void Dispose()
        {
            Stream.Dispose();
            Hash.Dispose();
        }
    }

    private readonly Guid _localDeviceId;
    private readonly SandboxedFileService _fileService;
    private readonly Func<Guid, Guid, bool>? _sessionAuthorizer;
    private readonly ConcurrentDictionary<string, DateTimeOffset> _seenCorrelationIds = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<Guid, ActiveUpload> _activeUploads = new();
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _activeDownloads = new();

    public int ActiveUploadCount => _activeUploads.Count;
    public int ActiveDownloadCount => _activeDownloads.Count;

    public AgentFileRelayHandler(
        Guid localDeviceId,
        SandboxedFileService fileService,
        Func<Guid, Guid, bool>? sessionAuthorizer = null)
    {
        if (localDeviceId == Guid.Empty)
        {
            throw new ArgumentException("Local device ID must be non-empty.", nameof(localDeviceId));
        }

        _localDeviceId = localDeviceId;
        _fileService = fileService ?? throw new ArgumentNullException(nameof(fileService));
        _sessionAuthorizer = sessionAuthorizer;
    }

    public async Task<FileRelayResponseDto> HandleRequestAsync(
        FileRelayRequestDto request,
        Func<FileRelayChunkDto, CancellationToken, Task>? sendDownloadChunkAsync = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.TargetDeviceId != _localDeviceId)
        {
            return Fail(request.CorrelationId, "TARGET_MISMATCH", "Request is not addressed to this Windows device.");
        }

        if (request.ExpiresAtUtc <= DateTimeOffset.UtcNow)
        {
            return Fail(request.CorrelationId, "REQUEST_EXPIRED", "Relay request has expired.");
        }

        if (string.IsNullOrWhiteSpace(request.CorrelationId) ||
            !_seenCorrelationIds.TryAdd(request.CorrelationId, request.ExpiresAtUtc))
        {
            return Fail(request.CorrelationId, "REPLAY_REJECTED", "Duplicate or replayed correlation ID.");
        }

        if (_sessionAuthorizer is not null && !_sessionAuthorizer(request.CallerDeviceId, request.SessionId))
        {
            return Fail(request.CorrelationId, "SESSION_UNAUTHORIZED", "Caller is not authorized for this session.");
        }

        try
        {
            return request.OperationType switch
            {
                FileRelayOperationType.ListRoots => Ok(request.CorrelationId, new FileRootsResponse
                {
                    Roots = _fileService.GetRootAliases(),
                    MaxUploadBytes = _fileService.MaxUploadBytes,
                    ChunkSizeBytes = Math.Min(_fileService.ChunkSizeBytes, MaxChunkBytes)
                }),
                FileRelayOperationType.ListDirectory => Ok(request.CorrelationId,
                    await _fileService.ListDirectoryAsync(Deserialize<FileLocationRequest>(request.PayloadJson), cancellationToken)),
                FileRelayOperationType.GetMetadata => Ok(request.CorrelationId,
                    await _fileService.GetMetadataAsync(Deserialize<FileLocationRequest>(request.PayloadJson), cancellationToken)),
                FileRelayOperationType.CreateDirectory => Ok(request.CorrelationId,
                    await _fileService.CreateDirectoryAsync(Deserialize<CreateDirectoryRequest>(request.PayloadJson).Target, cancellationToken)),
                FileRelayOperationType.Rename => Ok(request.CorrelationId,
                    await _fileService.RenameAsync(Deserialize<RenameFileRequest>(request.PayloadJson), cancellationToken)),
                FileRelayOperationType.Delete => await HandleDeleteAsync(request, cancellationToken),
                FileRelayOperationType.UploadBegin => HandleUploadBegin(request),
                FileRelayOperationType.UploadChunk => await HandleUploadChunkAsync(request, cancellationToken),
                FileRelayOperationType.UploadCommit => await HandleUploadCommitAsync(request, cancellationToken),
                FileRelayOperationType.DownloadBegin => await HandleDownloadBeginAsync(request, sendDownloadChunkAsync, cancellationToken),
                FileRelayOperationType.CancelTransfer => HandleCancel(request),
                _ => Fail(request.CorrelationId, "UNSUPPORTED_OPERATION", "Unsupported file relay operation.")
            };
        }
        catch (UnauthorizedAccessException ex)
        {
            return Fail(request.CorrelationId, "ACCESS_DENIED", ex.Message);
        }
        catch (FileNotFoundException ex)
        {
            return Fail(request.CorrelationId, "NOT_FOUND", ex.Message);
        }
        catch (DirectoryNotFoundException ex)
        {
            return Fail(request.CorrelationId, "NOT_FOUND", ex.Message);
        }
        catch (InvalidDataException ex)
        {
            var code = ex.Message.Contains("maximum allowed size", StringComparison.OrdinalIgnoreCase)
                ? "PAYLOAD_TOO_LARGE"
                : "INVALID_DATA";
            return Fail(request.CorrelationId, code, ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return Fail(request.CorrelationId, "CONFLICT", ex.Message);
        }
        catch (ArgumentException ex)
        {
            return Fail(request.CorrelationId, "INVALID_ARGUMENT", ex.Message);
        }
        catch (OperationCanceledException)
        {
            return Fail(request.CorrelationId, "CANCELLED", "Operation was cancelled.");
        }
        finally
        {
            PruneExpiredCorrelationIds();
        }
    }

    private async Task<FileRelayResponseDto> HandleDeleteAsync(FileRelayRequestDto request, CancellationToken ct)
    {
        var req = Deserialize<DeleteFileRequest>(request.PayloadJson);
        await _fileService.DeleteAsync(req, ct);
        return Ok<object?>(request.CorrelationId, null);
    }

    private FileRelayResponseDto HandleUploadBegin(FileRelayRequestDto request)
    {
        var dto = Deserialize<FileRelayUploadBeginDto>(request.PayloadJson);
        if (_activeUploads.Count >= MaxConcurrentUploads)
        {
            throw new InvalidOperationException("Too many concurrent uploads in progress.");
        }
        var finalPath = _fileService.ResolveSafePath(dto.Target.RootAlias, dto.Target.RelativePath);
        if (dto.ExpectedSizeBytes > _fileService.MaxUploadBytes)
        {
            throw new InvalidDataException($"Upload exceeds maximum allowed size of {_fileService.MaxUploadBytes} bytes.");
        }

        if (Directory.Exists(finalPath))
        {
            throw new InvalidOperationException("Target path is an existing directory.");
        }

        if (File.Exists(finalPath) && !dto.Overwrite)
        {
            throw new InvalidOperationException("File already exists and overwrite is disabled.");
        }

        var parentDir = Path.GetDirectoryName(finalPath);
        if (string.IsNullOrEmpty(parentDir) || !Directory.Exists(parentDir))
        {
            throw new DirectoryNotFoundException("Target parent directory does not exist.");
        }

        var tempPath = Path.Combine(parentDir, $"{TempFilePrefix}{dto.TransferId:N}");
        var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, MaxChunkBytes, useAsync: true);
        var active = new ActiveUpload
        {
            TransferId = dto.TransferId,
            CallerDeviceId = request.CallerDeviceId,
            SessionId = request.SessionId,
            Target = dto.Target,
            Overwrite = dto.Overwrite,
            TempPath = tempPath,
            FinalPath = finalPath,
            Stream = stream,
            Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256),
            ExpectedSha256Hex = dto.ExpectedSha256Hex
        };

        if (!_activeUploads.TryAdd(dto.TransferId, active))
        {
            active.Dispose();
            TryDeleteQuietly(tempPath);
            throw new InvalidOperationException("TransferId already exists.");
        }

        return Ok<object?>(request.CorrelationId, new { dto.TransferId });
    }

    private async Task<FileRelayResponseDto> HandleUploadChunkAsync(FileRelayRequestDto request, CancellationToken ct)
    {
        var chunk = Deserialize<FileRelayChunkDto>(request.PayloadJson);
        if (!_activeUploads.TryGetValue(chunk.TransferId, out var active))
        {
            return Fail(request.CorrelationId, "TRANSFER_NOT_FOUND", "Active upload transfer not found.");
        }

        if (active.CallerDeviceId != request.CallerDeviceId || active.SessionId != request.SessionId)
        {
            return Fail(request.CorrelationId, "TRANSFER_UNAUTHORIZED", "Cross-session or cross-device transfer access denied.");
        }

        if (chunk.ChunkIndex != active.NextChunkIndex)
        {
            CleanupUpload(chunk.TransferId);
            return Fail(request.CorrelationId, "OUT_OF_ORDER_CHUNK", "Unexpected chunk sequence index.");
        }

        var bytes = string.IsNullOrEmpty(chunk.DataBase64)
            ? Array.Empty<byte>()
            : Convert.FromBase64String(chunk.DataBase64);

        if (bytes.Length > MaxChunkBytes)
        {
            CleanupUpload(chunk.TransferId);
            throw new InvalidDataException($"Chunk exceeds maximum size of {MaxChunkBytes} bytes.");
        }

        active.BytesWritten += bytes.Length;
        if (active.BytesWritten > _fileService.MaxUploadBytes)
        {
            CleanupUpload(chunk.TransferId);
            throw new InvalidDataException($"Upload exceeds maximum allowed size of {_fileService.MaxUploadBytes} bytes.");
        }

        if (bytes.Length > 0)
        {
            active.Hash.AppendData(bytes);
            await active.Stream.WriteAsync(bytes, ct);
        }

        active.NextChunkIndex++;
        return Ok<object?>(request.CorrelationId, new { chunk.TransferId, active.BytesWritten });
    }

    private async Task<FileRelayResponseDto> HandleUploadCommitAsync(FileRelayRequestDto request, CancellationToken ct)
    {
        var dto = Deserialize<FileRelayUploadCommitDto>(request.PayloadJson);
        if (!_activeUploads.TryGetValue(dto.TransferId, out var active))
        {
            return Fail(request.CorrelationId, "TRANSFER_NOT_FOUND", "Active upload transfer not found.");
        }

        if (active.CallerDeviceId != request.CallerDeviceId || active.SessionId != request.SessionId)
        {
            return Fail(request.CorrelationId, "TRANSFER_UNAUTHORIZED", "Cross-session or cross-device transfer access denied.");
        }

        _activeUploads.TryRemove(dto.TransferId, out _);
        try
        {
            await active.Stream.FlushAsync(ct);
            var actualSha = Convert.ToHexString(active.Hash.GetHashAndReset()).ToLowerInvariant();
            active.Dispose();

            var expectedSha = !string.IsNullOrWhiteSpace(dto.ExpectedSha256Hex)
                ? dto.ExpectedSha256Hex.Trim()
                : active.ExpectedSha256Hex?.Trim();

            if (!string.IsNullOrWhiteSpace(expectedSha) &&
                !string.Equals(actualSha, expectedSha, StringComparison.OrdinalIgnoreCase))
            {
                TryDeleteQuietly(active.TempPath);
                return Fail(request.CorrelationId, "HASH_MISMATCH", "Uploaded SHA-256 checksum does not match expected digest.");
            }

            if (File.Exists(active.FinalPath) && !active.Overwrite)
            {
                TryDeleteQuietly(active.TempPath);
                return Fail(request.CorrelationId, "CONFLICT", "File already exists and overwrite is disabled.");
            }

            _fileService.ResolveSafePath(active.Target.RootAlias, active.Target.RelativePath);
            File.Move(active.TempPath, active.FinalPath, active.Overwrite);
            var info = new FileInfo(active.FinalPath);

            return Ok(request.CorrelationId, new FileTransferResultDto
            {
                RootAlias = active.Target.RootAlias,
                RelativePath = active.Target.RelativePath,
                SizeBytes = info.Length,
                Sha256Hex = actualSha,
                LastModifiedUtc = info.LastWriteTimeUtc
            });
        }
        catch
        {
            active.Dispose();
            TryDeleteQuietly(active.TempPath);
            throw;
        }
    }

    private async Task<FileRelayResponseDto> HandleDownloadBeginAsync(
        FileRelayRequestDto request,
        Func<FileRelayChunkDto, CancellationToken, Task>? sendDownloadChunkAsync,
        CancellationToken cancellationToken)
    {
        if (sendDownloadChunkAsync is null)
        {
            return Fail(request.CorrelationId, "NO_STREAM_SINK", "Download stream sink is not configured.");
        }

        var dto = Deserialize<FileRelayDownloadBeginDto>(request.PayloadJson);
        var meta = await _fileService.GetMetadataAsync(dto.Target, cancellationToken);
        if (meta.IsDirectory)
        {
            return Fail(request.CorrelationId, "IS_DIRECTORY", "Cannot download a directory.");
        }

        using var dlCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (_activeDownloads.Count >= MaxConcurrentDownloads)
        {
            return Fail(request.CorrelationId, "CONFLICT", "Too many concurrent downloads in progress.");
        }
        if (!_activeDownloads.TryAdd(dto.TransferId, dlCts))
        {
            return Fail(request.CorrelationId, "CONFLICT", "TransferId already exists.");
        }

        try
        {
            var chunkSize = Math.Clamp(dto.ChunkSizeBytes, 4096, MaxChunkBytes);
            var buffer = new byte[chunkSize];
            int chunkIndex = 0;
            long totalRead = 0;

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using var readStream = await _fileService.OpenReadAsync(dto.Target, dlCts.Token);

            int read;
            while ((read = await readStream.ReadAsync(buffer.AsMemory(0, buffer.Length), dlCts.Token)) > 0)
            {
                totalRead += read;
                sha.AppendData(buffer, 0, read);
                await sendDownloadChunkAsync(new FileRelayChunkDto
                {
                    TransferId = dto.TransferId,
                    CorrelationId = request.CorrelationId,
                    CallerDeviceId = request.CallerDeviceId,
                    TargetDeviceId = _localDeviceId,
                    SessionId = request.SessionId,
                    ChunkIndex = chunkIndex++,
                    DataBase64 = Convert.ToBase64String(buffer, 0, read),
                    IsLastChunk = false
                }, dlCts.Token);
            }

            // Always send terminating marker chunk.
            await sendDownloadChunkAsync(new FileRelayChunkDto
            {
                TransferId = dto.TransferId,
                CorrelationId = request.CorrelationId,
                CallerDeviceId = request.CallerDeviceId,
                TargetDeviceId = _localDeviceId,
                SessionId = request.SessionId,
                ChunkIndex = chunkIndex,
                DataBase64 = string.Empty,
                IsLastChunk = true
            }, dlCts.Token);

            return Ok(request.CorrelationId, new FileTransferResultDto
            {
                RootAlias = dto.Target.RootAlias,
                RelativePath = meta.RelativePath,
                SizeBytes = totalRead,
                Sha256Hex = Convert.ToHexString(sha.GetHashAndReset()).ToLowerInvariant(),
                LastModifiedUtc = meta.LastModifiedUtc
            });
        }
        finally
        {
            _activeDownloads.TryRemove(dto.TransferId, out _);
        }
    }

    private FileRelayResponseDto HandleCancel(FileRelayRequestDto request)
    {
        var dto = Deserialize<FileRelayCancelDto>(request.PayloadJson);
        if (_activeUploads.TryGetValue(dto.TransferId, out var upload))
        {
            if (upload.CallerDeviceId != request.CallerDeviceId || upload.SessionId != request.SessionId)
            {
                return Fail(request.CorrelationId, "TRANSFER_UNAUTHORIZED", "Cannot cancel another session's transfer.");
            }
            CleanupUpload(dto.TransferId);
            return Ok<object?>(request.CorrelationId, new { Cancelled = true });
        }

        if (_activeDownloads.TryRemove(dto.TransferId, out var dlCts))
        {
            dlCts.Cancel();
            return Ok<object?>(request.CorrelationId, new { Cancelled = true });
        }

        return Ok<object?>(request.CorrelationId, new { Cancelled = false });
    }

    public void HandleDisconnect()
    {
        foreach (var id in _activeUploads.Keys.ToList())
        {
            CleanupUpload(id);
        }

        foreach (var (id, cts) in _activeDownloads)
        {
            if (_activeDownloads.TryRemove(id, out _))
            {
                cts.Cancel();
            }
        }
    }

    private void CleanupUpload(Guid transferId)
    {
        if (_activeUploads.TryRemove(transferId, out var active))
        {
            active.Dispose();
            TryDeleteQuietly(active.TempPath);
        }
    }

    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

    private FileRelayResponseDto Ok<T>(string correlationId, T payload) => new()
    {
        CorrelationId = correlationId,
        ResponderDeviceId = _localDeviceId,
        Success = true,
        PayloadJson = payload is null ? null : JsonSerializer.Serialize(payload, WebJsonOptions)
    };

    private FileRelayResponseDto Fail(string correlationId, string code, string message) => new()
    {
        CorrelationId = correlationId,
        ResponderDeviceId = _localDeviceId,
        Success = false,
        ErrorCode = code,
        ErrorMessage = message
    };

    private static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json) ?? throw new ArgumentException($"Invalid payload for {typeof(T).Name}.");

    private void PruneExpiredCorrelationIds()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var (corrId, exp) in _seenCorrelationIds)
        {
            if (exp <= now)
            {
                _seenCorrelationIds.TryRemove(corrId, out _);
            }
        }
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
        catch { }
    }

    public void Dispose()
    {
        HandleDisconnect();
    }
}
