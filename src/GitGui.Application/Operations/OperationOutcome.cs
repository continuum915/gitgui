using GitGui.Application.Sessions;

namespace GitGui.Application.Operations;

public enum OperationStatus
{
    Succeeded,

    /// <summary>Refused before running: busy, stale, or an unsupported state. Nothing was changed.</summary>
    Rejected,

    Failed,

    /// <summary>Interrupted by the user or window closing; the repository outcome is ambiguous.</summary>
    Cancelled
}

/// <summary>Result of one admitted operation. Contains no UI types.</summary>
public sealed record OperationOutcome(
    string Operation,
    OperationStatus Status,
    string Message,
    RepositorySnapshot? Snapshot = null)
{
    /// <summary>Structured, sanitized diagnostics (e.g. Git stderr) for an expandable details area.</summary>
    public string? Details { get; init; }

    /// <summary>True when the repository change was applied, even if a follow-up step failed.</summary>
    public bool WriteCompleted { get; init; }

    public IReadOnlyList<string>? Warnings { get; init; }

    /// <summary>True when a Fetch would settle what this outcome leaves unknown (offered on the toast).</summary>
    public bool SuggestsFetch { get; init; }

    /// <summary>The lock file Git found in its way ("Unable to create '….lock': File exists"), as Git printed it; offered for removal.</summary>
    public string? LockPath { get; init; }

    public bool IsSuccess => Status == OperationStatus.Succeeded;

    public IReadOnlyList<string> WarningList => Warnings ?? Array.Empty<string>();

    public static OperationOutcome Succeeded(string operation, string message, RepositorySnapshot? snapshot = null) =>
        new(operation, OperationStatus.Succeeded, message, snapshot) { WriteCompleted = true };

    public static OperationOutcome Rejected(string operation, string message, RepositorySnapshot? snapshot = null) =>
        new(operation, OperationStatus.Rejected, message, snapshot);

    public static OperationOutcome Failed(
        string operation,
        string message,
        string? details = null,
        RepositorySnapshot? snapshot = null,
        bool writeCompleted = false) =>
        new(operation, OperationStatus.Failed, message, snapshot) { Details = details, WriteCompleted = writeCompleted };

    public static OperationOutcome Cancelled(string operation, string message, RepositorySnapshot? snapshot = null) =>
        new(operation, OperationStatus.Cancelled, message, snapshot);

    public static OperationOutcome Busy(string operation) =>
        Rejected(operation, "Another operation is still running. Wait for it to finish, then try again.");

    public OperationOutcome WithWarnings(IReadOnlyList<string> warnings) =>
        warnings.Count == 0 ? this : this with { Warnings = [.. WarningList, .. warnings] };
}
