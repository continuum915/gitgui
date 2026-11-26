using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

public sealed class GitRepositoryLocatorTests
{
    [Fact]
    public async Task ResolveRepositoryRootAsync_ThrowsForMissingDirectory()
    {
        var locator = new GitRepositoryLocator(new GitProcessRunner());
        var executable = new GitGui.Domain.Git.GitExecutableInfo("git", "test", GitGui.Domain.Git.GitExecutableSourceKind.SystemDiscovered);

        var exception = await Assert.ThrowsAsync<DirectoryNotFoundException>(
            () => locator.ResolveRepositoryRootAsync("/path/that/does/not/exist", executable));

        Assert.Contains("does not exist", exception.Message);
    }
}
