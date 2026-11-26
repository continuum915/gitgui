using GitGui.Application.Changes;
using GitGui.Application.Commit;
using GitGui.Application.Logging;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

public sealed class LoggingTests
{
    private sealed class RecordingLog : IAppLog
    {
        public List<(AppLogLevel Level, string Message)> Entries { get; } = new();

        public void Write(AppLogLevel level, string message) => Entries.Add((level, message));

        public string All => string.Join("\n", Entries.Select(entry => $"{entry.Level}: {entry.Message}"));
    }

    private readonly RecordingLog _log = new();
    private readonly FakeGit _git = new();
    private readonly RepositorySessionService _sessions;
    private readonly MutationRunner _mutations;

    public LoggingTests()
    {
        SynchronizationContext.SetSynchronizationContext(null);
        var coordinator = new OperationCoordinator();
        _sessions = new RepositorySessionService(coordinator, _git, _git, _git, _log);
        _mutations = new MutationRunner(coordinator, _sessions, _log);
    }

    private async Task<RepositorySnapshot> OpenAsync(params GitFileStatus[] files)
    {
        _git.AddRepository(Harness.RepoA, Harness.Status(files));
        return (await _sessions.OpenAsync(Harness.RepoA)).Snapshot!;
    }

    [Fact]
    public async Task Opening_logs_the_git_version_once_and_the_outcome_without_the_repository_path()
    {
        await OpenAsync();
        await _sessions.OpenAsync(Harness.RepoA);

        Assert.Equal(1, _log.Entries.Count(entry => entry.Message.StartsWith("Using Git")));
        Assert.Contains("Open repository: Succeeded", _log.All);
        Assert.DoesNotContain(Harness.RepoA, _log.All);
    }

    [Fact]
    public async Task A_successful_commit_is_logged_without_the_commit_text()
    {
        var snapshot = await OpenAsync(Harness.StagedModified("a.txt"));
        var commits = new CommitWorkflow(_mutations, _git, new FakeMerge());

        await commits.CommitAsync(new CommitRequest(snapshot.Session.Id, snapshot.Revision, "Secret summary text", "secret body"));

        Assert.Contains(_log.Entries, entry => entry.Level == AppLogLevel.Info && entry.Message == "Commit: Succeeded");
        Assert.DoesNotContain("Secret summary", _log.All);
        Assert.DoesNotContain("secret body", _log.All);
    }

    [Fact]
    public async Task A_git_failure_is_logged_with_its_type_and_exit_code_but_not_its_output()
    {
        var snapshot = await OpenAsync(Harness.Modified("a.txt"));
        _git.IndexFailure = new GitCommandException("Unable to stage.", new GitCommandResult(128, "fatal: token=hunter2", string.Empty));
        var changes = new RepositoryChangesWorkflow(_mutations, _git);

        await changes.ApplyAsync(new FileActionRequest(snapshot.Session.Id, snapshot.Revision, FileAction.Stage, ["a.txt"]));

        Assert.Contains(_log.Entries, entry => entry.Level == AppLogLevel.Error && entry.Message == "Stage: GitCommandException (git exit code 128)");
        Assert.Contains(_log.Entries, entry => entry.Level == AppLogLevel.Error && entry.Message.StartsWith("Stage: Failed"));
        Assert.DoesNotContain("hunter2", _log.All);
    }

    [Fact]
    public async Task Rejections_and_cancellations_are_warnings_with_their_message()
    {
        var snapshot = await OpenAsync();
        var commits = new CommitWorkflow(_mutations, _git, new FakeMerge());

        await commits.CommitAsync(new CommitRequest(snapshot.Session.Id, snapshot.Revision, "x", ""));

        Assert.Contains(_log.Entries, entry => entry.Level == AppLogLevel.Warning && entry.Message.StartsWith("Commit: Rejected - Nothing is staged"));
    }

    [Fact]
    public async Task A_failed_open_is_logged_as_an_error()
    {
        await _sessions.OpenAsync(@"C:\not\a\repo");

        Assert.Contains(_log.Entries, entry => entry.Level == AppLogLevel.Error && entry.Message.StartsWith("Open repository: Failed"));
    }
}
