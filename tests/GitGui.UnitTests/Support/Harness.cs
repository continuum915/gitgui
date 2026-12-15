using GitGui.Application.Branches;
using GitGui.Application.Stashes;
using GitGui.Application.Changes;
using GitGui.Application.Commit;
using GitGui.Application.CommitActions;
using GitGui.Application.Compare;
using GitGui.Application.Diff;
using GitGui.Application.FileHistory;
using GitGui.Application.Merge;
using GitGui.Application.History;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Application.Rebase;
using GitGui.Application.Remote;
using GitGui.Application.Sessions;
using GitGui.Application.Worktrees;
using GitGui.Application.Hosting;
using GitGui.Application.Identity;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Composes the real application services over <see cref="FakeGit"/>, as the composition root does.</summary>
internal sealed class Harness
{
    /// <param name="keepUiContext">
    /// Headless UI tests run on Avalonia's dispatcher and need view models to capture its context.
    /// Plain unit tests clear the context so notifications are synchronous.
    /// </param>
    public Harness(bool keepUiContext = false)
    {
        if (!keepUiContext)
        {
            SynchronizationContext.SetSynchronizationContext(null);
        }

        Git = new FakeGit();
        Explorer = new FakeFileExplorer();
        Terminal = new FakeTerminalLauncher();
        Stash = new FakeStash();
        Merge = new FakeMerge();
        Rebase = new FakeRebase();
        CommitActions = new FakeCommitActions();
        InteractiveRebase = new FakeInteractiveRebase();
        Compare = new FakeCompare();
        FileHistory = new FakeFileHistory();
        ConflictFiles = new FakeConflicts();
        Coordinator = new OperationCoordinator();
        Sessions = new RepositorySessionService(Coordinator, Git, Git, Git);
        Preferences = new RepositoryPreferencesService(Git, Git);
        Open = new RepositoryOpenWorkflow(Sessions, Preferences);
        Groups = new RepositoryGroupsWorkflow(Open, Preferences, Git);
        Create = new FakeCreate(Git);
        CreateWorkflow = new RepositoryCreateWorkflow(Coordinator, Create, Git, Open);
        Mutations = new MutationRunner(Coordinator, Sessions);
        Changes = new RepositoryChangesWorkflow(Mutations, Git);
        Ignore = new IgnoreWorkflow(Mutations, Sessions, Ignores);
        Discards = new DiscardWorkflow(Mutations, Git);
        Hunks = new HunkWorkflow(Mutations, Git, Git);
        History = new HistoryWorkflow(Sessions, Git);
        Branches = new BranchWorkflow(Sessions, Git);
        BranchChanges = new BranchChangeWorkflow(Mutations, Git, Git, Stash);
        BranchEdits = new BranchEditWorkflow(Mutations, Git, Git);
        BranchDeletes = new BranchDeleteWorkflow(Mutations, Git, Git);
        RemoteBranchDeletes = new RemoteBranchDeleteWorkflow(Mutations, Git, Git);
        BranchCreateAts = new BranchCreateAtWorkflow(Mutations, Git, Git, Git, Stash);
        Commits = new CommitWorkflow(Mutations, Git, Merge);
        Fetch = new FetchWorkflow(Mutations, Git);
        Pull = new PullWorkflow(Mutations, Git);
        Push = new PushWorkflow(Mutations, Git);
        ForcePush = new ForcePushWorkflow(Mutations, Sessions, Git);
        LockFiles = new LockFileWorkflow(Mutations, Sessions, Coordinator, LockFileDisk, Time);
        Diffs = new RepositoryDiffWorkflow(Sessions, Git);
        Drafts = new CommitDraftService(Git);
        Stashes = new StashWorkflow(Sessions, Stash, Git);
        TagReads = new GitGui.Application.Tags.TagWorkflow(Sessions, Mutations, Tags, new StashedSwitch(Git, Stash));
        StashChanges = new StashChangeWorkflow(Mutations, Stash, Stash);
        WorktreeReads = new WorktreeWorkflow(Sessions, Worktrees);
        Identities = new IdentityWorkflow(Sessions, Identity, Mutations, Coordinator);
        SavedIdentities = new SavedIdentitiesWorkflow(Open, Preferences, Identity, SshConfig, Git);
        RemoteRepositories = new RemoteRepositoryWorkflow(SavedIdentities, Identity, Git, Credentials, HostingApi);
        WorktreeChanges = new WorktreeChangeWorkflow(Mutations, Worktrees, Open, Sessions, Create);
        Merges = new MergeWorkflow(Mutations, Sessions, Merge, Git);
        Rebases = new RebaseWorkflow(Mutations, Sessions, Rebase, Git);
        Continues = new ContinueWorkflow(Mutations, Rebase);
        CherryPicks = new CherryPickWorkflow(Mutations, Sessions, CommitActions, Git);
        Reverts = new RevertWorkflow(Mutations, Sessions, CommitActions, Git);
        Resets = new ResetWorkflow(Mutations, Sessions, CommitActions, Git);
        EditCommits = new InteractiveRebaseWorkflow(Mutations, Sessions, InteractiveRebase, Git);
        Aborts = new AbortWorkflow(Mutations, Merge);
        Conflicts = new ConflictWorkflow(Mutations, Sessions, Git);
        ConflictEditor = new ConflictEditorWorkflow(Mutations, Sessions, ConflictFiles, Git);
        Compares = new CompareWorkflow(Sessions, Compare, Worktrees, Git);
        Files = new FileHistoryWorkflow(Sessions, FileHistory, FileHistory, Git, Git);
    }

    public FakeCompare Compare { get; }

    public FakeFileHistory FileHistory { get; }

    public FileHistoryWorkflow Files { get; }

    public CompareWorkflow Compares { get; }

    public FakeGit Git { get; }

    public FakeFileExplorer Explorer { get; }

    public FakeTerminalLauncher Terminal { get; }

    /// <summary>The shared Ignore whitespace option the diff view model sets.</summary>
    public GitGui.Application.Diff.DiffWhitespace Whitespace { get; } = new();

    public FakeStash Stash { get; }

    public FakeTags Tags { get; } = new();

    public FakeIgnores Ignores { get; } = new();

    public IgnoreWorkflow Ignore { get; }

    public FakeMerge Merge { get; }

    public MergeWorkflow Merges { get; }

    public FakeRebase Rebase { get; }

    public RebaseWorkflow Rebases { get; }

    public FakeInteractiveRebase InteractiveRebase { get; }

    public InteractiveRebaseWorkflow EditCommits { get; }

    public ContinueWorkflow Continues { get; }

    public FakeCommitActions CommitActions { get; }

    public CherryPickWorkflow CherryPicks { get; }

    public RevertWorkflow Reverts { get; }

    public ResetWorkflow Resets { get; }

    public AbortWorkflow Aborts { get; }

    public ConflictWorkflow Conflicts { get; }

    public FakeConflicts ConflictFiles { get; }

    public ConflictEditorWorkflow ConflictEditor { get; }

    public FakeCreate Create { get; }

    public RepositoryCreateWorkflow CreateWorkflow { get; }

    public FakeWorktrees Worktrees => Git.Worktrees;

    public WorktreeWorkflow WorktreeReads { get; }

    /// <summary>The identity reads; arrange what they return on <see cref="Identity"/>.</summary>
    public FakeIdentity Identity { get; } = new();

    public IdentityWorkflow Identities { get; }

    /// <summary>Saved identities, over <see cref="Identity"/> and <see cref="SshConfig"/>.</summary>
    public SavedIdentitiesWorkflow SavedIdentities { get; }

    /// <summary>Remote repositories for the Clone dialog, over <see cref="Credentials"/> and <see cref="HostingApi"/>.</summary>
    public RemoteRepositoryWorkflow RemoteRepositories { get; }

    public FakeCredentials Credentials { get; } = new();

    public FakeHostingApi HostingApi { get; } = new();

    public FakeSshConfig SshConfig { get; } = new();

    public WorktreeChangeWorkflow WorktreeChanges { get; }

    public StashWorkflow Stashes { get; }

    public GitGui.Application.Tags.TagWorkflow TagReads { get; }

    public StashChangeWorkflow StashChanges { get; }

    public OperationCoordinator Coordinator { get; }

    public RepositorySessionService Sessions { get; }

    public RepositoryPreferencesService Preferences { get; }

    public RepositoryOpenWorkflow Open { get; }

    public RepositoryGroupsWorkflow Groups { get; }

    public MutationRunner Mutations { get; }

    public RepositoryChangesWorkflow Changes { get; }

    public DiscardWorkflow Discards { get; }

    public HunkWorkflow Hunks { get; }

    public HistoryWorkflow History { get; }

    public BranchWorkflow Branches { get; }

    public BranchChangeWorkflow BranchChanges { get; }

    public BranchEditWorkflow BranchEdits { get; }

    public BranchDeleteWorkflow BranchDeletes { get; }

    public RemoteBranchDeleteWorkflow RemoteBranchDeletes { get; }

    public BranchCreateAtWorkflow BranchCreateAts { get; }

    public CommitWorkflow Commits { get; }

    public FetchWorkflow Fetch { get; }

    public PullWorkflow Pull { get; }

    public PushWorkflow Push { get; }

    public ForcePushWorkflow ForcePush { get; }

    /// <summary>The lock files on the fake disk, for Remove lock file.</summary>
    public FakeLockFiles LockFileDisk { get; } = new();

    /// <summary>Remove lock file's clock (a lock file's age).</summary>
    public ManualTime Time { get; } = new();

    public LockFileWorkflow LockFiles { get; }

    public RepositoryDiffWorkflow Diffs { get; }

    public CommitDraftService Drafts { get; }

    public const string RepoA = @"C:\repos\a";
    public const string RepoB = @"C:\repos\b";

    public static GitFileStatus File(string path, GitFileState index, GitFileState work, string? original = null, bool unmerged = false) =>
        new(path, original, index, work, unmerged);

    public static GitRepositoryStatus Status(params GitFileStatus[] files) =>
        new(new GitRepositoryBranchStatus("main", null, 0, 0), files, files.Any(file => file.IsUnmerged));

    public static GitFileStatus Modified(string path) => File(path, GitFileState.Unmodified, GitFileState.Modified);

    public static GitFileStatus StagedModified(string path) => File(path, GitFileState.Modified, GitFileState.Unmodified);

    /// <summary>Adds repository A with a status and opens it.</summary>
    public async Task<RepositorySnapshot> OpenAAsync(params GitFileStatus[] files)
    {
        Git.AddRepository(RepoA, Status(files), @"C:\repos\a\nested");
        var outcome = await Sessions.OpenAsync(RepoA);
        return outcome.Snapshot ?? throw new InvalidOperationException(outcome.Message);
    }

    public FileActionRequest Stage(RepositorySnapshot snapshot, params string[] paths) =>
        new(snapshot.Session.Id, snapshot.Revision, FileAction.Stage, paths);

    public FileActionRequest Unstage(RepositorySnapshot snapshot, params string[] paths) =>
        new(snapshot.Session.Id, snapshot.Revision, FileAction.Unstage, paths);
}
