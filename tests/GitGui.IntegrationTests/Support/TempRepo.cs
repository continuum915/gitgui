using GitGui.Application.Branches;
using GitGui.Application.Changes;
using GitGui.Application.Commit;
using GitGui.Application.Diff;
using GitGui.Application.Remote;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Application.Stashes;
using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.IntegrationTests.Support;

/// <summary>A throwaway real repository with its own identity, so tests never depend on the machine's Git config.</summary>
internal sealed class TempRepo : IDisposable
{
    private static readonly GitProcessRunner Runner = new();
    private static GitExecutableInfo? _executable;

    private TempRepo(string root, GitExecutableInfo executable)
    {
        Root = root;
        Executable = executable;
    }

    public string Root { get; }

    public GitExecutableInfo Executable { get; }

    public static async Task<TempRepo> CreateAsync(bool withInitialCommit = false)
    {
        _executable ??= await new GitInstallationService(Runner).ResolveAsync(new GitInstallationRequest());
        var root = Path.Combine(Path.GetTempPath(), $"gitgui-it-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        var repo = new TempRepo(root, _executable);
        await repo.GitAsync("init", "-q", "-b", "main");
        await repo.GitAsync("config", "user.name", "Test User");
        await repo.GitAsync("config", "user.email", "test@example.com");
        await repo.GitAsync("config", "commit.gpgsign", "false");
        await repo.GitAsync("config", "core.autocrlf", "false");

        if (withInitialCommit)
        {
            repo.Write("README.md", "# readme\n");
            await repo.GitAsync("add", "README.md");
            await repo.GitAsync("commit", "-q", "-m", "initial");
        }

        return repo;
    }

    /// <summary>A bare repository to act as a remote that lives on disk (no network involved).</summary>
    public static async Task<TempRepo> CreateBareAsync()
    {
        _executable ??= await new GitInstallationService(Runner).ResolveAsync(new GitInstallationRequest());
        var root = Path.Combine(Path.GetTempPath(), $"gitgui-it-{Guid.NewGuid():N}.git");
        Directory.CreateDirectory(root);

        var repo = new TempRepo(root, _executable);
        await repo.GitAsync("init", "-q", "--bare", "-b", "main");
        return repo;
    }

    /// <summary>A second working copy of <paramref name="remote"/>, standing in for another person or machine.</summary>
    public static async Task<TempRepo> CloneAsync(TempRepo remote)
    {
        _executable ??= await new GitInstallationService(Runner).ResolveAsync(new GitInstallationRequest());
        var root = Path.Combine(Path.GetTempPath(), $"gitgui-it-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);

        var repo = new TempRepo(root, _executable);
        await repo.GitAsync("clone", "-q", remote.Root, ".");
        await repo.GitAsync("config", "user.name", "Other User");
        await repo.GitAsync("config", "user.email", "other@example.com");
        await repo.GitAsync("config", "commit.gpgsign", "false");
        await repo.GitAsync("config", "core.autocrlf", "false");
        return repo;
    }

    /// <summary>A repository with one pushed commit whose upstream is a bare "origin" on disk.</summary>
    public static async Task<(TempRepo Local, TempRepo Origin)> CreateWithOriginAsync()
    {
        var origin = await CreateBareAsync();
        var local = await CreateAsync(withInitialCommit: true);
        await local.GitAsync("remote", "add", "origin", origin.Root);
        await local.GitAsync("push", "-q", "-u", "origin", "main");
        return (local, origin);
    }

    public async Task<string> GitAsync(params string[] arguments)
    {
        var result = await Runner.RunAsync(Executable.ExecutablePath, Root, arguments);
        result.EnsureSuccess($"git {string.Join(' ', arguments)} failed");
        return result.StandardOutput;
    }

    /// <summary>Runs Git and returns the result without throwing, for commands expected to fail.</summary>
    public Task<GitCommandResult> TryGitAsync(params string[] arguments) =>
        Runner.RunAsync(Executable.ExecutablePath, Root, arguments);

    public void Write(string relativePath, string content)
    {
        var full = Path.Combine(Root, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }

    public string Read(string relativePath) => File.ReadAllText(Path.Combine(Root, relativePath));

    public bool Exists(string relativePath) => File.Exists(Path.Combine(Root, relativePath));

    public void Dispose()
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(Root, "*", SearchOption.AllDirectories))
            {
                File.SetAttributes(file, FileAttributes.Normal);
            }

            Directory.Delete(Root, recursive: true);
        }
        catch (IOException)
        {
            // Temp cleanup is best effort; a locked file must not fail the test.
        }
    }
}

/// <summary>The real application stack over real Git, composed like the app's composition root.</summary>
internal sealed class RealStack
{
    public RealStack(TimeSpan? timeout = null)
    {
        var runner = new GitProcessRunner();
        Coordinator = new OperationCoordinator(timeout);
        Sessions = new RepositorySessionService(
            Coordinator,
            new GitInstallationService(runner),
            new GitRepositoryLocator(runner),
            new GitRepositoryStatusService(runner, new GitStatusParser()));

        var mutations = new MutationRunner(Coordinator, Sessions);
        Changes = new RepositoryChangesWorkflow(mutations, new GitIndexService(runner));
        Conflicts = new ConflictWorkflow(mutations, Sessions, new GitIndexService(runner));
        ConflictEditor = new ConflictEditorWorkflow(mutations, Sessions, new GitConflictService(runner), new GitIndexService(runner));
        Discards = new DiscardWorkflow(mutations, new GitDiscardService(runner));
        Hunks = new HunkWorkflow(mutations, new GitHunkService(runner), new GitDiscardService(runner));
        var branchReader = new GitBranchService(runner);
        BranchChanges = new BranchChangeWorkflow(mutations, branchReader, new GitBranchChangeService(runner), new GitStashChangeService(runner));
        BranchEdits = new BranchEditWorkflow(mutations, branchReader, new GitBranchChangeService(runner));
        BranchDeletes = new BranchDeleteWorkflow(mutations, branchReader, new GitBranchChangeService(runner));
        BranchCreateAts = new BranchCreateAtWorkflow(mutations, branchReader, new GitBranchChangeService(runner), new GitRemoteService(runner), new GitStashChangeService(runner));
        Commits = new CommitWorkflow(mutations, new GitCommitService(runner), new GitMergeService(runner));
        Diffs = new RepositoryDiffWorkflow(Sessions, new GitDiffService(runner));
        var remotes = new GitRemoteService(runner);
        Fetch = new FetchWorkflow(mutations, remotes);
        Pull = new PullWorkflow(mutations, remotes);
        Push = new PushWorkflow(mutations, remotes);
        ForcePush = new ForcePushWorkflow(mutations, Sessions, remotes);
        RemoteBranchDeletes = new RemoteBranchDeleteWorkflow(mutations, branchReader, remotes);
        LockFiles = new LockFileWorkflow(mutations, Sessions, Coordinator, new GitLockFileService(runner));
        var stashReader = new GitStashService(runner);
        Stashes = new StashWorkflow(Sessions, stashReader, new GitHistoryService(runner));
        StashChanges = new StashChangeWorkflow(mutations, stashReader, new GitStashChangeService(runner));
        Tags = new GitGui.Application.Tags.TagWorkflow(Sessions, mutations, new GitTagService(runner), new StashedSwitch(branchReader, new GitStashChangeService(runner)));
        History = new GitGui.Application.History.HistoryWorkflow(Sessions, new GitHistoryService(runner));
        EditCommits = new GitGui.Application.Rebase.InteractiveRebaseWorkflow(mutations, Sessions, new GitInteractiveRebaseService(runner), new GitHistoryService(runner));
    }

    public GitGui.Application.Rebase.InteractiveRebaseWorkflow EditCommits { get; }

    public GitGui.Application.Tags.TagWorkflow Tags { get; }

    public GitGui.Application.History.HistoryWorkflow History { get; }

    public LockFileWorkflow LockFiles { get; }

    public OperationCoordinator Coordinator { get; }

    public RepositorySessionService Sessions { get; }

    public RepositoryChangesWorkflow Changes { get; }

    public ConflictWorkflow Conflicts { get; }

    public ConflictEditorWorkflow ConflictEditor { get; }

    public DiscardWorkflow Discards { get; }

    public HunkWorkflow Hunks { get; }

    public BranchChangeWorkflow BranchChanges { get; }

    public BranchEditWorkflow BranchEdits { get; }

    public BranchDeleteWorkflow BranchDeletes { get; }

    public BranchCreateAtWorkflow BranchCreateAts { get; }

    public RemoteBranchDeleteWorkflow RemoteBranchDeletes { get; }

    public CommitWorkflow Commits { get; }

    public RepositoryDiffWorkflow Diffs { get; }

    public FetchWorkflow Fetch { get; }

    public PullWorkflow Pull { get; }

    public PushWorkflow Push { get; }

    public ForcePushWorkflow ForcePush { get; }

    public StashWorkflow Stashes { get; }

    public StashChangeWorkflow StashChanges { get; }

    public async Task<RepositorySnapshot> OpenAsync(string path)
    {
        var outcome = await Sessions.OpenAsync(path);
        return outcome.Snapshot ?? throw new InvalidOperationException(outcome.Message);
    }

    public async Task<OperationOutcome> StageAsync(params string[] paths) =>
        await Changes.ApplyAsync(new FileActionRequest(Sessions.Current!.Session.Id, Sessions.Current.Revision, FileAction.Stage, paths));

    public async Task<OperationOutcome> UnstageAsync(params string[] paths) =>
        await Changes.ApplyAsync(new FileActionRequest(Sessions.Current!.Session.Id, Sessions.Current.Revision, FileAction.Unstage, paths));

    public async Task<OperationOutcome> CommitAsync(string summary, string body = "") =>
        await Commits.CommitAsync(new CommitRequest(Sessions.Current!.Session.Id, Sessions.Current.Revision, summary, body));

    public async Task<GitDiffContent> DiffAsync(string path, GitDiffSide side)
    {
        var snapshot = Sessions.Current!;
        var result = await Diffs.LoadAsync(new DiffRequest(snapshot.Session.Id, snapshot.Revision, path, side));
        return result.Content ?? throw new InvalidOperationException($"{result.Status}: {result.Message}");
    }
}
