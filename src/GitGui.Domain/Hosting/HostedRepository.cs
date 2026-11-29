namespace GitGui.Domain.Hosting;

/// <summary>A repository a hosting service lists for an account (GitHub: owner/name).</summary>
public sealed record HostedRepository(string Owner, string Name)
{
    public string? Description { get; init; }

    public bool IsPrivate { get; init; }

    public bool IsFork { get; init; }

    public bool IsArchived { get; init; }

    public DateTimeOffset UpdatedAt { get; init; }

    /// <summary>"owner/name".</summary>
    public string FullName => $"{Owner}/{Name}";
}
