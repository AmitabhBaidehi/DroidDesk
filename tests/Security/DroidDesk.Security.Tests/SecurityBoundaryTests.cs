using DroidDesk.Contracts.v1;
using DroidDesk.Windows.Commands;
using DroidDesk.Windows.Files;
using Xunit;

namespace DroidDesk.Security.Tests;

public sealed class SecurityBoundaryTests
{
    [Theory]
    [InlineData("powershell -enc AAAA")]
    [InlineData("cmd.exe /c whoami")]
    [InlineData("unknown.command")]
    public async Task AllowlistedCommandExecutor_RejectsUnallowlistedCommands(string commandKey)
    {
        var executor = new AllowlistedCommandExecutor();
        var result = await executor.ExecuteAsync(new ExecuteCommandRequest
        {
            SessionId = Guid.NewGuid(),
            CommandKey = commandKey
        });

        Assert.Equal(CommandExecutionState.Rejected, result.State);
    }

    [Theory]
    [InlineData("..\\..\\Windows\\System32")]
    [InlineData("../secrets.txt")]
    [InlineData("C:\\Windows\\System32\\cmd.exe")]
    public void SandboxedFileService_RejectsPathTraversalAndAbsolutePaths(string maliciousPath)
    {
        var root = Path.Combine(Path.GetTempPath(), "DroidDeskSandboxTest");
        var service = new SandboxedFileService(new Dictionary<string, string>
        {
            ["shared_drop"] = root
        });

        Assert.Throws<UnauthorizedAccessException>(() =>
            service.ResolveSafePath("shared_drop", maliciousPath));
    }

    [Fact]
    public void SandboxedFileService_RejectsSiblingPrefixBypass()
    {
        var baseDir = Path.Combine(Path.GetTempPath(), "DroidDeskSandboxTest");
        var root = Path.Combine(baseDir, "Drop");
        var service = new SandboxedFileService(new Dictionary<string, string>
        {
            ["shared_drop"] = root
        });

        Assert.Throws<UnauthorizedAccessException>(() =>
            service.ResolveSafePath("shared_drop", "..\\DropSecret\\secret.txt"));
    }

    [Fact]
    public void RegisterDeviceRequest_FailsValidationWhenDeviceNameTooShort()
    {
        var request = new RegisterDeviceRequest
        {
            DeviceName = "ab",
            Role = DeviceRole.AndroidClient,
            PublicKeyBase64 = new string('A', 64)
        };

        var context = new System.ComponentModel.DataAnnotations.ValidationContext(request);
        var results = new List<System.ComponentModel.DataAnnotations.ValidationResult>();
        var isValid = System.ComponentModel.DataAnnotations.Validator.TryValidateObject(request, context, results, validateAllProperties: true);

        Assert.False(isValid);
        Assert.NotEmpty(results);
    }
}
