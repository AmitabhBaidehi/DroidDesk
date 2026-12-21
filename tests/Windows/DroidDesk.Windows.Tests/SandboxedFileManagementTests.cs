using System.Security.Cryptography;
using System.Text;
using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Files;
using Xunit;

namespace DroidDesk.Windows.Tests;

public sealed class SandboxedFileManagementTests : IDisposable
{
    private readonly string _tempRoot;
    private readonly SandboxedFileService _service;
    private readonly Guid _sessionId = Guid.NewGuid();

    public SandboxedFileManagementTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"droiddesk_files_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
        _service = new SandboxedFileService(
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["shared_files"] = _tempRoot },
            maxUploadBytes: 1024 * 1024,
            chunkSizeBytes: 4096);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
            {
                Directory.Delete(_tempRoot, recursive: true);
            }
        }
        catch { }
    }

    [Fact]
    public async Task DirectoryCrudAndListing_WorkWithinSandboxAndOrderFoldersFirst()
    {
        var mkdir = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "docs" };
        var created = await _service.CreateDirectoryAsync(mkdir);
        Assert.True(created.IsDirectory);
        Assert.Equal("docs", created.RelativePath);

        var fileBytes = Encoding.UTF8.GetBytes("hello droiddesk");
        var sha = Convert.ToHexString(SHA256.HashData(fileBytes)).ToLowerInvariant();
        await using (var ms = new MemoryStream(fileBytes))
        {
            var uploaded = await _service.UploadStreamAsync(
                new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "alpha.txt" },
                ms,
                overwrite: false,
                expectedSha256Hex: sha);
            Assert.Equal(fileBytes.Length, uploaded.SizeBytes);
            Assert.Equal(sha, uploaded.Sha256Hex);
        }

        // Hidden temp file must not appear in listing.
        await File.WriteAllTextAsync(Path.Combine(_tempRoot, ".droiddesk-tmp-abc123"), "partial");

        var listing = await _service.ListDirectoryAsync(new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "" });
        Assert.Equal(2, listing.Entries.Count);
        Assert.True(listing.Entries[0].IsDirectory);
        Assert.Equal("docs", listing.Entries[0].Name);
        Assert.Equal("alpha.txt", listing.Entries[1].Name);
        Assert.DoesNotContain(listing.Entries, e => e.Name.StartsWith(".droiddesk-tmp-"));

        // Download matches source bytes exactly.
        await using (var readStream = await _service.OpenReadAsync(new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "alpha.txt" }))
        using (var copy = new MemoryStream())
        {
            await readStream.CopyToAsync(copy);
            Assert.Equal(fileBytes, copy.ToArray());
        }

        // Rename file.
        var renamed = await _service.RenameAsync(new RenameFileRequest
        {
            Source = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "alpha.txt" },
            NewName = "beta.txt"
        });
        Assert.Equal("beta.txt", renamed.Name);
        Assert.Equal("beta.txt", renamed.RelativePath);

        // Delete file & directory.
        await _service.DeleteAsync(new DeleteFileRequest
        {
            Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "beta.txt" }
        });
        await _service.DeleteAsync(new DeleteFileRequest
        {
            Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "docs" },
            Recursive = true
        });

        var afterDelete = await _service.ListDirectoryAsync(new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "" });
        Assert.Empty(afterDelete.Entries);
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("sub/../../outside.txt")]
    [InlineData("%2e%2e/outside.txt")]
    [InlineData("sub%2f..%2foutside.txt")]
    [InlineData("sub%5cfile.txt")]
    [InlineData("C:\\Windows\\System32")]
    [InlineData("/etc/passwd")]
    [InlineData("file.txt:stream")]
    [InlineData("CON")]
    [InlineData("NUL.txt")]
    public void ResolveSafePath_RejectsTraversalEncodedAndDangerousPaths(string badPath)
    {
        Assert.Throws<UnauthorizedAccessException>(() => _service.ResolveSafePath("shared_files", badPath));
    }

    [Fact]
    public async Task UploadStreamAsync_RejectsOversizedAndShaMismatch_AndCleansUpTempFiles()
    {
        var oversized = new byte[1024 * 1024 + 10];
        await using (var ms = new MemoryStream(oversized))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => _service.UploadStreamAsync(
                new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "big.bin" },
                ms,
                overwrite: true));
        }

        var small = Encoding.UTF8.GetBytes("integrity check");
        await using (var ms = new MemoryStream(small))
        {
            await Assert.ThrowsAsync<InvalidDataException>(() => _service.UploadStreamAsync(
                new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "badhash.txt" },
                ms,
                overwrite: true,
                expectedSha256Hex: new string('0', 64)));
        }

        Assert.Empty(Directory.GetFiles(_tempRoot, ".droiddesk-tmp-*"));
        Assert.False(File.Exists(Path.Combine(_tempRoot, "big.bin")));
        Assert.False(File.Exists(Path.Combine(_tempRoot, "badhash.txt")));
    }

    [Fact]
    public async Task UploadStreamAsync_PreventsUnauthorizedOverwrite_AndSupportsConcurrentUploads()
    {
        var data = Encoding.UTF8.GetBytes("v1");
        await using (var ms1 = new MemoryStream(data))
        {
            await _service.UploadStreamAsync(
                new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "same.txt" },
                ms1,
                overwrite: false);
        }

        await using (var ms2 = new MemoryStream(Encoding.UTF8.GetBytes("v2")))
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UploadStreamAsync(
                new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "same.txt" },
                ms2,
                overwrite: false));
        }

        // Concurrent uploads to distinct files.
        var tasks = Enumerable.Range(0, 6).Select(async i =>
        {
            var bytes = Encoding.UTF8.GetBytes($"concurrent payload {i}");
            await using var ms = new MemoryStream(bytes);
            return await _service.UploadStreamAsync(
                new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = $"c_{i}.txt" },
                ms,
                overwrite: true);
        });
        var results = await Task.WhenAll(tasks);
        Assert.Equal(6, results.Length);
        Assert.Empty(Directory.GetFiles(_tempRoot, ".droiddesk-tmp-*"));
    }

    [Fact]
    public async Task RootDeleteAndRename_AndUnknownRoot_AreRejected()
    {
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.DeleteAsync(new DeleteFileRequest
        {
            Target = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "" },
            Recursive = true
        }));

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => _service.RenameAsync(new RenameFileRequest
        {
            Source = new FileLocationRequest { SessionId = _sessionId, RootAlias = "shared_files", RelativePath = "" },
            NewName = "renamed"
        }));

        Assert.Throws<UnauthorizedAccessException>(() => _service.ResolveSafePath("nonexistent_root", ""));
    }
}
