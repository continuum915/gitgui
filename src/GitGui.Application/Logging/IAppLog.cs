using GitGui.Application.Operations;
using GitGui.Domain.Git;

namespace GitGui.Application.Logging;

public enum AppLogLevel
{
    Info,
    Warning,
    Error
}

/// <summary>
/// Diagnostic log for failures after the fact. Writers never throw and never block the caller.
/// Never pass commit text, file contents or credentials.
/// </summary>
public interface IAppLog
{
    void Write(AppLogLevel level, string message);
}

/// <summary>The default log: discards everything, so tests and tools stay quiet.</summary>
public sealed class NullAppLog : IAppLog
{
    public static readonly NullAppLog Instance = new();

    public void Write(AppLogLevel level, string message)
    {
    }
}

/// <summary>Consistent, privacy-conscious log lines for operation outcomes and failures.</summary>
public static class OutcomeLogging
{
    /// <summary>
    /// Logs the operation and its status. The message is included only when the operation did not succeed:
    /// success messages can contain commit summaries.
    /// </summary>
    public static void LogOutcome(this IAppLog log, OperationOutcome outcome)
    {
        var level = outcome.Status switch
        {
            OperationStatus.Succeeded => AppLogLevel.Info,
            OperationStatus.Failed => AppLogLevel.Error,
            _ => AppLogLevel.Warning
        };

        var line = $"{outcome.Operation}: {outcome.Status}";
        log.Write(level, outcome.IsSuccess ? line : $"{line} - {outcome.Message}");
    }

    /// <summary>Logs an exception type and, for Git failures, the exit code. No stack trace and no Git output.</summary>
    public static void LogFailure(this IAppLog log, string operation, Exception exception)
    {
        var exit = exception is GitCommandException git ? $" (git exit code {git.ExitCode})" : string.Empty;
        log.Write(AppLogLevel.Error, $"{operation}: {exception.GetType().Name}{exit}");
    }
}
