using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Application;

/// <summary>What <see cref="MutationRunner"/> reports after a cancel.</summary>
public sealed class MutationRunnerTests
{
    private readonly Harness _h = new();
    private volatile bool _writing;

    private MutationPlan Holding(RepositorySnapshot snapshot) =>
        new("Tidy", snapshot.Session.Id, snapshot.Revision, (_, _) => Task.FromResult<string?>(null), async (_, token) =>
        {
            _writing = true;
            await Task.Delay(Timeout.Infinite, token);
            return "done";
        });

    private async Task<OperationOutcome> CancelAsync(MutationPlan plan)
    {
        var running = _h.Mutations.RunAsync(plan);
        await Ui.UntilAsync(() => _writing);
        _h.Coordinator.CancelActive();
        return await running;
    }

    [Fact]
    public async Task A_plan_without_its_own_account_keeps_the_generic_text_and_marks_status_stale()
    {
        var snapshot = await _h.OpenAAsync();

        var outcome = await CancelAsync(Holding(snapshot));

        Assert.Equal("Tidy was cancelled. It may or may not have been applied; refresh to see the actual state.", outcome.Message);
        Assert.True(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task A_plan_that_does_not_re_read_gives_its_account_and_asks_for_a_refresh()
    {
        var snapshot = await _h.OpenAAsync();
        var reads = _h.Git.StatusCalls.Count;

        var outcome = await CancelAsync(Holding(snapshot) with { Interrupted = () => new Interruption("Tidy stopped early.", "how to finish", true) });

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Equal("Tidy stopped early. Refresh to see the current state.", outcome.Message);
        Assert.Equal(("how to finish", true), (outcome.Details, outcome.SuggestsFetch));
        Assert.Equal(reads + 1, _h.Git.StatusCalls.Count);
        Assert.True(_h.Sessions.Current!.IsStale);
    }

    [Fact]
    public async Task The_re_read_after_a_cancel_runs_while_the_operation_slot_is_still_held()
    {
        var snapshot = await _h.OpenAAsync();
        var busyDuringReRead = false;
        var plan = Holding(snapshot) with { Interrupted = () => new Interruption("Tidy stopped early."), ReReadAfterInterrupt = true };
        var running = _h.Mutations.RunAsync(plan);
        await Ui.UntilAsync(() => _writing);
        _h.Git.StatusHook = (_, _) =>
        {
            busyDuringReRead = _h.Coordinator.IsBusy;
            return Task.CompletedTask;
        };

        _h.Coordinator.CancelActive();
        var outcome = await running;

        Assert.Equal("Tidy stopped early.", outcome.Message);
        Assert.True(busyDuringReRead);
        Assert.False(_h.Sessions.Current!.IsStale);
        Assert.False(_h.Coordinator.IsBusy);
    }

    [Fact]
    public async Task A_time_limit_keeps_the_generic_text_even_when_the_plan_has_its_own_account()
    {
        var snapshot = await _h.OpenAAsync();
        var plan = Holding(snapshot) with
        {
            Timeout = TimeSpan.FromMilliseconds(50),
            Interrupted = () => new Interruption("Tidy stopped early."),
            ReReadAfterInterrupt = true
        };

        var outcome = await _h.Mutations.RunAsync(plan);

        Assert.Equal(OperationStatus.Cancelled, outcome.Status);
        Assert.Contains("time limit", outcome.Message);
        Assert.True(_h.Sessions.Current!.IsStale);
    }
}
