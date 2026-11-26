namespace GitGui.Domain.App;

/// <summary>How the conflict editor shows open regions: side by side or inline markers, and whether the base is shown.</summary>
public sealed record ConflictLayout(bool Inline, bool ShowBase)
{
    public static ConflictLayout Default { get; } = new(false, false);
}
