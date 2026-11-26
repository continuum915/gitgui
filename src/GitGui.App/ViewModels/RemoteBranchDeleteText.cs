using GitGui.Application.Branches;

namespace GitGui.App.ViewModels;

/// <summary>
/// The "Delete origin/feature/x?" dialog's wording and shape for each state of its <see cref="RemoteBranchDeleteForm"/>
///. Warn, never withhold: the loss, the default branch and the command are shown, and the
/// delete is always offered.
/// </summary>
public static class RemoteBranchDeleteText
{
    public const string StopTracking = "Stop tracking";

    /// <summary>The row menu's item: "Delete on origin…".</summary>
    public static string MenuLabel(string remote) => $"Delete on {remote}…";

    /// <summary>The dialog for <paramref name="form"/>, in its current state; <see cref="Apply"/> keeps it in step.</summary>
    public static DialogViewModel Dialog(RemoteBranchDeleteForm form)
    {
        var dialog = new DialogViewModel($"Delete {form.FullName}?", DialogTone.Danger) { Body = form, Subtitle = $"Tip {form.Branch.ShortTipId}" };
        Apply(dialog, form);
        return dialog;
    }

    /// <summary>Command, callouts and buttons for the form's state.</summary>
    public static void Apply(DialogViewModel dialog, RemoteBranchDeleteForm form)
    {
        dialog.Command = form.IsLoading ? null : Command(form.Remote, form.Name, form.Branch.TipId);
        dialog.Callouts.Clear();
        foreach (var callout in Callouts(form))
        {
            dialog.Callouts.Add(callout);
        }

        dialog.Buttons.Clear();
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton($"Delete on {form.Remote}", DialogViewModel.Confirmed, DialogButtonKind.Danger, () => !form.IsLoading);
    }

    /// <summary>The push the app runs, readable: the lease is the tip the dialog shows.</summary>
    public static string Command(string remote, string name, string tipId) =>
        $"git push --force-with-lease=refs/heads/{name}:{tipId} --delete {remote} refs/heads/{name}";

    /// <summary>"These 3 commits are on no other branch, tag or remote branch here. …"</summary>
    public static string LossLine(RemoteBranchDeleteForm form) => form.Loss?.Count switch
    {
        null => $"Which commits only {form.FullName} has could not be read, so they are not listed. Any that are on no other branch, tag or remote branch are removed from {form.Remote}, and become unreachable here.",
        0 => $"Every commit on {form.FullName} is also on another branch, tag or remote branch here, so no work is lost; only the name is removed from {form.Remote}.",
        1 => $"This commit is on no other branch, tag or remote branch here. Deleting the branch removes it from {form.Remote}, and here it becomes unreachable.",
        var count => $"These {count} commits are on no other branch, tag or remote branch here. Deleting the branch removes them from {form.Remote}, and here they become unreachable."
    };

    private static IEnumerable<Callout> Callouts(RemoteBranchDeleteForm form)
    {
        if (form.Read is not { } read)
        {
            yield break;
        }

        if (read.IsDefault)
        {
            yield return new Callout(CalloutKind.Warn,
                $"{form.Name} is {form.Remote}'s default branch. New clones, pull requests and builds that use it may break, and many servers refuse to delete it.");
        }

        var restore = $"To restore it afterwards: {RemoteBranchDeleteWorkflow.RestoreCommand(form.Remote, form.Name, form.Branch.TipId)}. This works while this clone still has the commits (Git's cleanup removes unreachable ones after 2 weeks or more).";
        var tracked = read.TrackedBy.Count switch
        {
            0 => string.Empty,
            1 => $" The local {read.TrackedBy[0].Name} tracks it and stays; {StopTracking} is offered afterwards.",
            _ => $" The local {string.Join(", ", read.TrackedBy.Select(branch => branch.Name))} track it and stay."
        };
        yield return new Callout(CalloutKind.Info, restore + tracked);
    }
}
