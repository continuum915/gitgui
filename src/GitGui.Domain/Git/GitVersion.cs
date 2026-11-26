namespace GitGui.Domain.Git;

/// <summary>A Git release number (major.minor.patch). Vendor suffixes such as ".windows.1" are ignored.</summary>
public readonly record struct GitVersion(int Major, int Minor, int Patch) : IComparable<GitVersion>
{
    /// <summary>The oldest Git the app's commands need. The binding requirement is <c>git restore --staged</c>, added in 2.23.</summary>
    public static GitVersion Minimum { get; } = new(2, 23, 0);

    /// <summary>Reads text such as "2.45.1.windows.1" or "2.39.5 (Apple Git-154)"; null when it is not a version.</summary>
    public static GitVersion? TryParse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var parts = text.Trim().Split(' ', 2)[0].Split('.');
        if (parts.Length < 2 || !int.TryParse(parts[0], out var major) || !int.TryParse(parts[1], out var minor))
        {
            return null;
        }

        var patch = parts.Length > 2 && int.TryParse(parts[2], out var parsed) ? parsed : 0;
        return major < 0 || minor < 0 || patch < 0 ? null : new GitVersion(major, minor, patch);
    }

    /// <summary>A warning when the version is known to be too old; null when it is fine or cannot be read.</summary>
    public static string? WarningFor(string? versionText) =>
        TryParse(versionText) is { } found && found.CompareTo(Minimum) < 0
            ? $"Git {found} is older than {Minimum}, which this app needs; some actions may fail. Update Git."
            : null;

    public int CompareTo(GitVersion other) =>
        (Major, Minor, Patch).CompareTo((other.Major, other.Minor, other.Patch));

    public override string ToString() => $"{Major}.{Minor}.{Patch}";
}
