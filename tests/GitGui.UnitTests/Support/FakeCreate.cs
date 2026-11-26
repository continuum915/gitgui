using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>
/// Clone and init in memory. A successful run registers the new folder with <see cref="FakeGit"/> as a repository, so
/// opening it afterwards works as for a real one (unless <see cref="Unopenable"/>).
/// </summary>
internal sealed class FakeCreate(FakeGit git) : IGitRepositoryCreateService
{
    /// <summary>Target paths that are not "missing" (the default).</summary>
    public Dictionary<string, CreateTargetState> Targets { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<(string Url, string Path)> CloneCalls { get; } = new();

    public List<(string Path, string Branch)> InitCalls { get; } = new();

    /// <summary>Runs inside the clone, before it finishes: report progress, wait for a gate, observe Cancel.</summary>
    public Func<IProgress<GitProgress>?, CancellationToken, Task>? CloneHook { get; set; }

    public Exception? Failure { get; set; }

    public bool UsesSubmodules { get; set; }

    /// <summary>The run succeeds but the result is not registered as a repository, so opening it fails.</summary>
    public bool Unopenable { get; set; }

    /// <summary>The branch a clone is on, as status reports it.</summary>
    public string ClonedBranch { get; set; } = "main";

    public static string PathOf(string location, string folderName) => $"{location.TrimEnd('\\', '/')}\\{folderName.Trim()}";

    public CreateTarget InspectTarget(string location, string folderName)
    {
        var path = PathOf(location, folderName);
        if (string.IsNullOrWhiteSpace(location) || string.IsNullOrWhiteSpace(folderName))
        {
            return new CreateTarget(path, CreateTargetState.Invalid);
        }

        return new CreateTarget(path, Targets.TryGetValue(path, out var state) ? state : CreateTargetState.Missing);
    }

    public async Task<GitCloneResult> CloneAsync(string url, string path, IProgress<GitProgress>? progress, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        CloneCalls.Add((url, path));
        if (CloneHook is not null)
        {
            await CloneHook(progress, cancellationToken);
        }

        cancellationToken.ThrowIfCancellationRequested();
        Finish(path, ClonedBranch, unborn: false);
        return new GitCloneResult(path, UsesSubmodules);
    }

    public Task InitAsync(string path, string initialBranch, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        InitCalls.Add((path, initialBranch));
        Finish(path, initialBranch, unborn: true);
        return Task.CompletedTask;
    }

    private void Finish(string path, string branch, bool unborn)
    {
        if (Failure is not null)
        {
            throw Failure;
        }

        Targets[path] = CreateTargetState.NotEmpty;
        if (!Unopenable)
        {
            git.AddRepository(path, Harness.Status() with { Branch = new GitRepositoryBranchStatus(branch, null, 0, 0, unborn) });
        }
    }
}
