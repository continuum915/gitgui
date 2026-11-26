using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.IntegrationTests;

public sealed class GitInstallationServiceTests
{
    [Fact]
    public async Task ResolveAsync_FindsSystemGit()
    {
        var service = new GitInstallationService(new GitProcessRunner());

        var executable = await service.ResolveAsync(new GitInstallationRequest());

        Assert.False(string.IsNullOrWhiteSpace(executable.ExecutablePath));
        Assert.False(string.IsNullOrWhiteSpace(executable.Version));
        Assert.True(File.Exists(executable.ExecutablePath));
    }

    [Fact]
    public async Task GitIndexService_StagesFile()
    {
        var tempDirectory = Path.Combine(Path.GetTempPath(), $"gitgui-index-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDirectory);

        var runner = new GitProcessRunner();
        var installationService = new GitInstallationService(runner);
        var executable = await installationService.ResolveAsync(new GitInstallationRequest());

        var initResult = await runner.RunAsync(executable.ExecutablePath, tempDirectory, ["init"], CancellationToken.None);
        initResult.EnsureSuccess();

        var filePath = Path.Combine(tempDirectory, "notes.txt");
        await File.WriteAllTextAsync(filePath, "hello");

        var indexService = new GitIndexService(runner);
        await indexService.StageAsync(tempDirectory, ["notes.txt"], executable);

        var statusResult = await runner.RunAsync(
            executable.ExecutablePath,
            tempDirectory,
            ["status", "--short"],
            CancellationToken.None);

        statusResult.EnsureSuccess();
        Assert.Contains("A  notes.txt", statusResult.StandardOutput);
    }
}
