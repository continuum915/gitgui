using GitGui.App.Commands;

namespace GitGui.UnitTests.Presentation;

public sealed class AsyncActionCommandTests
{
    public AsyncActionCommandTests() => SynchronizationContext.SetSynchronizationContext(null);

    [Fact]
    public async Task Exceptions_are_contained_and_reported_never_thrown_to_the_caller()
    {
        Exception? reported = null;
        var command = new AsyncActionCommand(_ => throw new InvalidOperationException("boom"), error => reported = error);

        await command.ExecuteAsync(null);

        Assert.Equal("boom", reported?.Message);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task Cancellation_is_not_an_error()
    {
        var reported = false;
        var command = new AsyncActionCommand(_ => throw new OperationCanceledException(), _ => reported = true);

        await command.ExecuteAsync(null);

        Assert.False(reported);
    }

    [Fact]
    public async Task The_command_is_unavailable_while_running_and_ignores_reentry()
    {
        var gate = new TaskCompletionSource();
        var runs = 0;
        var command = new AsyncActionCommand(async _ => { runs++; await gate.Task; }, _ => { });
        var changes = 0;
        command.CanExecuteChanged += (_, _) => changes++;

        var first = command.ExecuteAsync(null);
        var duringRun = command.CanExecute(null);
        await command.ExecuteAsync(null);
        gate.SetResult();
        await first;

        Assert.False(duringRun);
        Assert.Equal(1, runs);
        Assert.True(command.CanExecute(null));
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Availability_follows_the_predicate_and_parameter()
    {
        var command = new AsyncActionCommand(_ => Task.CompletedTask, _ => { }, parameter => parameter is "ok");

        Assert.True(command.CanExecute("ok"));
        Assert.False(command.CanExecute("no"));
    }

    [Fact]
    public async Task The_error_handler_receives_exceptions_from_async_void_execute()
    {
        var reported = new TaskCompletionSource<Exception>();
        var command = new AsyncActionCommand(_ => throw new InvalidOperationException("late"), reported.SetResult);

        command.Execute(null);

        Assert.Equal("late", (await reported.Task.WaitAsync(TimeSpan.FromSeconds(2))).Message);
    }
}
