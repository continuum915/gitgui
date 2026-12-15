namespace GitGui.Domain.Git;

/// <summary>What a switch does with local changes that would block it (the user's answer to "Your changes are in the way").</summary>
public enum SwitchStash
{
    /// <summary>Switch as Git would: changes that don't clash come along, and a clash makes Git refuse.</summary>
    None,

    /// <summary>Stash the changes (untracked files too, if chosen), switch, and leave the stash in the list.</summary>
    Keep,

    /// <summary>Stash, switch, and re-apply the stash; it is dropped only when it re-applied cleanly.</summary>
    Reapply
}

/// <summary>The answer to "Your changes are in the way": what to do, and whether untracked files go into the stash too.</summary>
/// <param name="IncludeUntracked">Stash untracked files as well (<c>-u</c>); left out, they stay in the working tree and come along.</param>
public sealed record SwitchStashChoice(SwitchStash Mode, bool IncludeUntracked = true)
{
    /// <summary>Switch as Git would.</summary>
    public static SwitchStashChoice None { get; } = new(SwitchStash.None);

    public static SwitchStashChoice Keep { get; } = new(SwitchStash.Keep);

    public static SwitchStashChoice Reapply { get; } = new(SwitchStash.Reapply);

    public bool Stashes => Mode != SwitchStash.None;
}

/// <summary>
/// Blocking changes: the changed files whose path also differs between HEAD and the switch's target. Only these make
/// <c>git switch</c> refuse; the others come along. Worked out from paths, not from Git's (translated) error text.
/// </summary>
public static class SwitchBlockers
{
    /// <summary>The message of the stash a switch makes. "automatic stash" lets <see cref="GitUncommittedConflict.LooksLikeAutostash"/> recognise it.</summary>
    public static string StashMessage(string target) => $"GitGui: automatic stash on switch to {target}";

    /// <summary>The files of <paramref name="files"/> whose path is in <paramref name="differing"/>, in the files' order.</summary>
    public static IReadOnlyList<GitFileStatus> Find(IEnumerable<GitFileStatus> files, IEnumerable<string> differing)
    {
        var paths = differing.ToHashSet(StringComparer.Ordinal);
        if (paths.Count == 0)
        {
            return [];
        }

        return files
            .Where(file => paths.Contains(file.Path) || (file.OriginalPath is { } original && paths.Contains(original)))
            .ToArray();
    }
}
