using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The Remove worktree confirmation for a worktree's state: a record whose folder is gone,
/// a clean worktree (normal confirmation), one with changes or a lock (danger confirmation, "warn, don't restrict"). The open
/// worktree says the window moves to the main worktree first. The branch is always kept; whether its work is in the base
/// (as the row last read it) is said, but does not change how hard the confirmation is.
/// </summary>
public static class WorktreeRemoveDialog
{
    public static (DialogViewModel Dialog, WorktreeRemoveForce Force) For(WorktreeRow row, GitChangeCount? count)
    {
        var kept = row.Worktree.Branch is { } branch ? $"Branch {branch} is kept." : "No branch is deleted.";
        var (dialog, force) = row switch
        {
            { IsMissing: true } => (Plain($"Forget worktree {row.Name}?", $"The folder {row.Path} no longer exists. This removes Git's record of it. {kept}", row.Path, "Forget"), WorktreeRemoveForce.None),
            { IsLocked: true } => (DialogViewModel.Destructive($"Remove locked worktree {row.Name}?",
                $"It is locked{(row.Worktree.LockReason is { } reason ? $" ({reason})" : string.Empty)}. {Loss(row, count)}",
                Command(row.Path, "--force --force"), "Unlock and remove", kept), WorktreeRemoveForce.Locked),
            _ when count is { Total: > 0 } => (DialogViewModel.Destructive($"Remove worktree {row.Name}?", Loss(row, count),
                Command(row.Path, "--force"), "Remove anyway", kept), WorktreeRemoveForce.Changes),
            _ => (Plain($"Remove worktree {row.Name}?", $"The folder {row.Path} is deleted. {kept}", row.Path, "Remove"), WorktreeRemoveForce.None)
        };

        if (!row.IsMissing && row.Base is { } text)
        {
            dialog.Callouts.Add(new Callout(CalloutKind.Info, text.RemoveLine));
        }

        if (row.IsOpen)
        {
            dialog.Callouts.Insert(0, new Callout(CalloutKind.Info, "This is the open worktree. The window switches to the main worktree first."));
        }

        return (dialog, force);
    }

    private static DialogViewModel Plain(string title, string subtitle, string path, string action)
    {
        var dialog = new DialogViewModel(title) { Subtitle = subtitle, Command = Command(path, null) };
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton(action, DialogViewModel.Confirmed, DialogButtonKind.Primary);
        return dialog;
    }

    private static string Loss(WorktreeRow row, GitChangeCount? count) => count switch
    {
        { Total: > 0 } => $"{Files(count.Changed, "changed file")}{(count.Changed > 0 && count.Untracked > 0 ? " and " : string.Empty)}{Files(count.Untracked, "untracked file")} in {row.Path} will be deleted. They are not in any commit.",
        null => $"Its uncommitted changes could not be read. Anything not committed in {row.Path} will be deleted.",
        _ => $"The folder {row.Path} is deleted."
    };

    private static string Files(int count, string noun) => count switch
    {
        0 => string.Empty,
        1 => $"1 {noun}",
        _ => $"{count} {noun}s"
    };

    private static string Command(string path, string? force) => force is null ? $"git worktree remove -- {path}" : $"git worktree remove {force} -- {path}";
}
