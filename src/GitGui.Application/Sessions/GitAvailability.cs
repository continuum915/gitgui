namespace GitGui.Application.Sessions;

public enum GitAvailabilityKind
{
    Ready,

    /// <summary>Found, but older than the app needs. Usable with a warning (warn, don't restrict).</summary>
    TooOld,

    /// <summary>Not found or not runnable; nothing can be opened until it is installed.</summary>
    Missing
}

/// <summary>Whether a usable Git was found, with a message for the user and optional technical details.</summary>
public sealed record GitAvailability(GitAvailabilityKind Kind, string? Message = null, string? Details = null)
{
    public static GitAvailability Ready { get; } = new(GitAvailabilityKind.Ready);

    public bool IsMissing => Kind == GitAvailabilityKind.Missing;
}
