using GitGui.App.Commands;

namespace GitGui.UnitTests.Presentation;

/// <summary>Fire-and-forget work started from events: nothing may escape to the dispatcher, which would end the app.</summary>
public sealed class BackgroundTests
{
    private readonly List<Exception> _reported = [];

    [Fact]
    public async Task A_cancelled_read_ends_quietly()
    {
        // A newer read cancels an older one (the Git process's WaitForExitAsync throws TaskCanceledException).
        var run = Background.RunAsync(() => Task.FromException(new TaskCanceledException()), _reported.Add);

        await run;

        Assert.True(run.IsCompletedSuccessfully);
        Assert.Empty(_reported);
    }

    [Fact]
    public async Task A_failure_is_reported_and_does_not_escape()
    {
        var failure = new InvalidOperationException("boom");

        var run = Background.RunAsync(() => Task.FromException(failure), _reported.Add);
        await run;

        Assert.True(run.IsCompletedSuccessfully);
        Assert.Same(failure, Assert.Single(_reported));
    }

    [Fact]
    public async Task Work_that_succeeds_reports_nothing()
    {
        var ran = false;

        await Background.RunAsync(() => { ran = true; return Task.CompletedTask; }, _reported.Add);

        Assert.True(ran);
        Assert.Empty(_reported);
    }
}
