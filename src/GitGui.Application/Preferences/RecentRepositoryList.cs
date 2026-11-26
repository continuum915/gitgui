namespace GitGui.Application.Preferences;

/// <summary>Deterministic recent-repository policy: newest first, platform-aware dedupe, fixed limit.</summary>
internal static class RecentRepositoryList
{
    public const int Limit = 8;

    /// <summary>How paths are compared: ignoring case on Windows, exactly elsewhere. Repository groups use the same rule.</summary>
    public static StringComparer Comparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static IReadOnlyList<string> Add(IEnumerable<string> existing, string selected) =>
        Normalize(existing.Prepend(selected));

    public static IReadOnlyList<string> Normalize(IEnumerable<string> paths) =>
        paths
            .Where(path => !string.IsNullOrWhiteSpace(path))
            .Distinct(Comparer)
            .Take(Limit)
            .ToArray();
}
