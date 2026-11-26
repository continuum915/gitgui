namespace GitGui.Infrastructure.Platform;

internal static class StatePaths
{
    /// <summary>Set to redirect all saved state (preferences, drafts), e.g. for portable or isolated runs.</summary>
    public const string OverrideVariable = "GITGUI_STATE_DIR";

    public static string File(string name)
    {
        var overrideDirectory = Environment.GetEnvironmentVariable(OverrideVariable);
        var directory = string.IsNullOrWhiteSpace(overrideDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GitGui")
            : overrideDirectory;

        return Path.Combine(directory, name);
    }
}
