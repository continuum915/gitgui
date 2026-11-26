namespace GitGui.Domain.Git;

/// <summary>A Git command that exited non-zero. Keeps structured output instead of discarding stderr.</summary>
public sealed class GitCommandException : InvalidOperationException
{
    public GitCommandException(string message, GitCommandResult result, bool isRefusal = false)
        : base(message)
    {
        ExitCode = result.ExitCode;
        IsRefusal = isRefusal;
        Details = GitDiagnostics.Sanitize(
            string.Join(Environment.NewLine, new[] { result.StandardError, result.StandardOutput }
                .Where(text => !string.IsNullOrWhiteSpace(text))
                .Select(text => text.Trim())));
    }

    public int ExitCode { get; }

    /// <summary>
    /// Git declined because of the repository's state (a non-fast-forward push, diverged history, changes it would
    /// overwrite) and changed nothing. Shown as a warning with the reason, not as an error.
    /// </summary>
    public bool IsRefusal { get; }

    /// <summary>Sanitized stderr/stdout, suitable for an expandable details area.</summary>
    public string Details { get; }

    /// <summary>
    /// The lock file Git could not create because it already exists ("Unable to create '…/main.lock': File exists"),
    /// exactly as Git printed it (usually absolute, with forward slashes), or null for any other failure.
    /// </summary>
    public string? LockPath { get; init; }

    /// <summary>
    /// A <c>--force-with-lease</c> push Git refused because the remote branch is no longer at the expected commit ("stale
    /// info"): someone pushed since the last fetch. Nothing was changed.
    /// </summary>
    public bool IsStaleLease { get; init; }
}
