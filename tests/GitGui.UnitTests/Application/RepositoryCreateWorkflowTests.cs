using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>Clone and init under the operation lock, then open the result.</summary>
public sealed class RepositoryCreateWorkflowTests
{
    private const string Parent = @"C:\src";
    private const string Ledger = @"C:\src\ledger";

    private readonly Harness _h = new();

    private RepositoryCreateWorkflow Workflow => _h.CreateWorkflow;

    private static CloneRequest Clone(string name = "ledger") => new("https://github.com/acme/ledger.git", Parent, name);

    [Fact]
    public async Task A_clone_opens_and_joins_the_recent_list()
    {
        var outcome = await Workflow.CloneAsync(Clone());

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Cloned ledger · on main", outcome.Message);
        Assert.Equal([("https://github.com/acme/ledger.git", Ledger)], _h.Create.CloneCalls);
        Assert.Equal(Ledger, _h.Sessions.Current?.Session.Root);
        Assert.Equal(Ledger, _h.Open.Recents[0]);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task The_lock_is_held_with_no_time_limit_and_progress_reaches_the_caller()
    {
        var gate = new TaskCompletionSource();
        var reports = new List<GitProgress>();
        _h.Create.CloneHook = async (progress, token) =>
        {
            progress?.Report(new GitProgress("Receiving objects", 42));
            await gate.Task.WaitAsync(token);
        };

        var run = Workflow.CloneAsync(Clone(), new SyncProgress(reports.Add));
        await Ui.UntilAsync(() => _h.Coordinator.IsBusy);

        Assert.Equal("Cloning ledger", _h.Coordinator.ActiveOperation);
        Assert.Equal([new GitProgress("Receiving objects", 42)], reports);
        Assert.Equal(OperationStatus.Rejected, (await _h.Sessions.OpenAsync(Harness.RepoA)).Status); // other work waits
        gate.SetResult();
        Assert.True((await run).IsSuccess);
    }

    [Fact]
    public async Task Cancel_stops_the_clone_and_opens_nothing()
    {
        _h.Create.CloneHook = (_, token) => Task.Delay(Timeout.Infinite, token);

        var run = Workflow.CloneAsync(Clone());
        await Ui.UntilAsync(() => _h.Coordinator.IsBusy);
        _h.Coordinator.CancelActive();
        var outcome = await run;

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal("Cloning ledger was cancelled. Nothing was left on disk.", outcome.Message);
        Assert.Null(_h.Sessions.Current);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task A_failed_clone_is_an_error_with_gits_output()
    {
        _h.Create.Failure = new GitCommandException("Could not reach github.com.", new GitCommandResult(128, "", "fatal: Could not resolve host: github.com"));

        var outcome = await Workflow.CloneAsync(Clone());

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.Equal("Could not reach github.com.", outcome.Message);
        Assert.Contains("Could not resolve host", outcome.Details);
        Assert.Null(_h.Sessions.Current);
    }

    [Fact]
    public async Task A_target_that_is_not_empty_is_refused_before_anything_runs()
    {
        _h.Create.Targets[Ledger] = CreateTargetState.NotEmpty;

        var outcome = await Workflow.CloneAsync(Clone());

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Equal($"{Ledger} already exists and is not empty.", outcome.Message);
        Assert.Empty(_h.Create.CloneCalls);
    }

    [Fact]
    public async Task A_clone_that_cannot_be_opened_is_kept_and_says_where_it_is()
    {
        _h.Create.Unopenable = true;

        var outcome = await Workflow.CloneAsync(Clone());

        Assert.Equal(OperationStatus.Failed, outcome.Status);
        Assert.True(outcome.WriteCompleted);
        Assert.StartsWith($"Cloned ledger to {Ledger}, but it could not be opened:", outcome.Message);
    }

    [Fact]
    public async Task A_clone_with_submodules_says_how_to_fetch_them()
    {
        _h.Create.UsesSubmodules = true;

        var outcome = await Workflow.CloneAsync(Clone());

        Assert.EndsWith("This repository uses submodules; run git submodule update --init in a terminal.", outcome.Message);
    }

    [Fact]
    public async Task Busy_refuses_a_clone()
    {
        using var lease = _h.Coordinator.TryBegin("Commit");

        var outcome = await Workflow.CloneAsync(Clone());

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_h.Create.CloneCalls);
    }

    [Fact]
    public async Task New_repository_inits_on_main_and_opens_it()
    {
        var outcome = await Workflow.InitAsync(new NewRepositoryRequest(Parent, "ledger"));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("Created ledger · make a first commit", outcome.Message);
        Assert.Equal([(Ledger, "main")], _h.Create.InitCalls);
        Assert.Equal(Ledger, _h.Sessions.Current?.Session.Root);
    }

    [Fact]
    public async Task New_repository_in_a_folder_that_is_not_empty_is_refused()
    {
        _h.Create.Targets[Ledger] = CreateTargetState.NotEmpty;

        var outcome = await Workflow.InitAsync(new NewRepositoryRequest(Parent, "ledger"));

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Empty(_h.Create.InitCalls);
    }

    private sealed class SyncProgress(Action<GitProgress> report) : IProgress<GitProgress>
    {
        public void Report(GitProgress value) => report(value);
    }
}
