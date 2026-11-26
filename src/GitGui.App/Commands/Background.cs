namespace GitGui.App.Commands;

/// <summary>
/// Starts work from an event handler without awaiting it. A cancelled run (a newer request replaced it) ends
/// quietly and any other failure goes to <c>report</c>: nothing escapes to the dispatcher, which would end the app.
/// </summary>
public static class Background
{
    public static void Run(Func<Task> work, Action<Exception> report) => _ = RunAsync(work, report);

    /// <summary>The run itself; the returned task never faults.</summary>
    public static async Task RunAsync(Func<Task> work, Action<Exception> report)
    {
        try
        {
            await work();
        }
        catch (OperationCanceledException)
        {
            // A newer request replaced this one.
        }
        catch (Exception exception)
        {
            report(exception);
        }
    }
}
