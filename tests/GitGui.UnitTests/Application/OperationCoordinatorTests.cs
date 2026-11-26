using GitGui.Application.Operations;

namespace GitGui.UnitTests.Application;

public sealed class OperationCoordinatorTests
{
    [Fact]
    public void Only_one_operation_is_admitted_and_release_allows_the_next()
    {
        var coordinator = new OperationCoordinator();

        using (var first = coordinator.TryBegin("first"))
        {
            Assert.NotNull(first);
            Assert.True(coordinator.IsBusy);
            Assert.Null(coordinator.TryBegin("second"));
        }

        Assert.False(coordinator.IsBusy);
        Assert.NotNull(coordinator.TryBegin("third"));
    }

    [Fact]
    public void Busy_changes_are_announced_on_begin_and_end()
    {
        var coordinator = new OperationCoordinator();
        var changes = new List<bool>();
        coordinator.BusyChanged += (_, _) => changes.Add(coordinator.IsBusy);

        coordinator.TryBegin("work")!.Dispose();

        Assert.Equal([true, false], changes);
    }

    [Fact]
    public void Disposing_a_lease_twice_releases_only_once()
    {
        var coordinator = new OperationCoordinator();
        var lease = coordinator.TryBegin("work")!;
        lease.Dispose();
        var next = coordinator.TryBegin("next");

        lease.Dispose();

        Assert.True(coordinator.IsBusy);
        Assert.NotNull(next);
    }

    [Fact]
    public void Shutdown_cancels_the_active_operation_and_refuses_new_ones()
    {
        var coordinator = new OperationCoordinator();
        using var lease = coordinator.TryBegin("work")!;

        coordinator.Shutdown();

        Assert.True(lease.Token.IsCancellationRequested);
        lease.Dispose();
        Assert.Null(coordinator.TryBegin("after"));
    }

    [Fact]
    public void Caller_cancellation_flows_into_the_lease_token()
    {
        var coordinator = new OperationCoordinator();
        using var source = new CancellationTokenSource();
        using var lease = coordinator.TryBegin("work", source.Token)!;

        source.Cancel();

        Assert.True(lease.Token.IsCancellationRequested);
    }

    [Fact]
    public void CancelActive_cancels_only_the_running_lease_and_keeps_the_slot_until_disposed()
    {
        var coordinator = new OperationCoordinator();
        Assert.False(coordinator.CancelActive());

        using var lease = coordinator.TryBegin("work")!;
        Assert.True(coordinator.CancelActive());

        Assert.True(lease.Token.IsCancellationRequested);
        Assert.False(lease.TimedOut);
        Assert.Equal("cancelled", lease.InterruptionReason);
        Assert.True(coordinator.IsBusy);
        Assert.False(coordinator.IsShutDown);
    }

    [Fact]
    public async Task A_lease_is_cancelled_and_flagged_when_the_time_limit_passes()
    {
        var coordinator = new OperationCoordinator(TimeSpan.FromMilliseconds(100));
        using var lease = coordinator.TryBegin("work")!;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(Timeout.Infinite, lease.Token));

        Assert.True(lease.TimedOut);
        Assert.Contains("time limit", lease.InterruptionReason);
    }

    [Fact]
    public async Task A_per_operation_limit_overrides_the_default_for_that_lease_only()
    {
        var coordinator = new OperationCoordinator(TimeSpan.FromMinutes(5));
        using (var quick = coordinator.TryBegin("quick", timeout: TimeSpan.FromMilliseconds(100))!)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.Delay(Timeout.Infinite, quick.Token));
            Assert.True(quick.TimedOut);
        }

        using var normal = coordinator.TryBegin("normal")!;
        Assert.Equal(TimeSpan.FromMinutes(5), normal.Timeout);
        Assert.False(normal.Token.IsCancellationRequested);
    }

    [Fact]
    public async Task A_user_cancel_is_not_reported_as_a_timeout_and_infinite_means_no_limit()
    {
        var coordinator = new OperationCoordinator(Timeout.InfiniteTimeSpan);
        using var lease = coordinator.TryBegin("work")!;

        await Task.Delay(150);
        Assert.False(lease.Token.IsCancellationRequested);

        lease.Cancel();
        Assert.False(lease.TimedOut);
    }
}
