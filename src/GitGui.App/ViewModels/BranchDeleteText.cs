using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The delete dialog's wording and shape for each state of its <see cref="BranchDeleteForm"/>: loading, the plain
/// <c>git branch -d</c> confirmation, and the force delete.
/// Warn, never withhold: the force delete says what is lost and shows the command, and is always offered.
/// </summary>
public static class BranchDeleteText
{
    public const string DeleteAnyway = "Delete anyway…";

    private const string Plain = "Delete branch";
    private const string Force = "Force delete";

    /// <summary>The dialog for <paramref name="form"/>, in its current state; <see cref="Apply"/> keeps it in step.</summary>
    public static DialogViewModel Dialog(BranchDeleteForm form)
    {
        var dialog = new DialogViewModel(Title(form), DialogTone.Danger) { Body = form, Subtitle = $"Tip {Short(form.Branch.TipId)}" };
        Apply(dialog, form);
        return dialog;
    }

    /// <summary>Title, command, callouts and buttons for the form's state.</summary>
    public static void Apply(DialogViewModel dialog, BranchDeleteForm form)
    {
        dialog.Title = Title(form);
        dialog.Command = form.IsLoading ? null : Command(form.Name, form.IsForce);
        dialog.Callouts.Clear();
        foreach (var callout in Callouts(form))
        {
            dialog.Callouts.Add(callout);
        }

        dialog.Buttons.Clear();
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton(form.IsForce || form.Forced ? Force : Plain, DialogViewModel.Confirmed, DialogButtonKind.Danger, () => !form.IsLoading);
    }

    public static string Command(string name, bool force) => $"git branch {(force ? "-D" : "-d")} -- {name}";

    /// <summary>"These 3 commits are on no other branch, tag or remote branch. Deleting the branch leaves them unreachable."</summary>
    public static string LossLine(string name, GitBranchLoss? loss) => loss?.Count switch
    {
        null => $"Which commits only {name} has could not be read, so they are not listed. Any that are on no other branch, tag or remote branch become unreachable.",
        0 => $"Every commit on {name} is also on another branch, tag or remote branch, so none become unreachable. Git refused the plain delete because {name} is not merged into its upstream or the branch you are on.",
        1 => "This commit is on no other branch, tag or remote branch. Deleting the branch leaves it unreachable.",
        var count => $"These {count} commits are on no other branch, tag or remote branch. Deleting the branch leaves them unreachable."
    };

    private static string Title(BranchDeleteForm form) => form.IsForce || form.Forced ? $"Force delete {form.Name}?" : $"Delete branch {form.Name}?";

    private static IEnumerable<Callout> Callouts(BranchDeleteForm form)
    {
        if (form.IsLoading)
        {
            yield break;
        }

        var restore = $"To restore it afterwards: git branch {form.Name} {form.Branch.TipId}";
        if (!form.IsForce)
        {
            yield return new Callout(CalloutKind.Danger, "The branch name is removed. Git only deletes it if all of its commits are merged; otherwise nothing changes and you are told why.");
            if (form.Read?.Problem is { } problem)
            {
                yield return new Callout(CalloutKind.Warn, $"Which commits only {form.Name} has could not be read. {problem}");
            }

            yield return new Callout(CalloutKind.Info, restore);
            yield break;
        }

        var cleanup = form.Loss is { IsNone: true } ? string.Empty : " This works until Git's cleanup removes unreachable commits (by default after 2 weeks or more).";
        var upstream = form.Branch.Upstream is { } tracked ? $" Its upstream setting is removed; {tracked} is not touched." : string.Empty;
        yield return new Callout(CalloutKind.Info, $"{restore}.{cleanup}{upstream}");
    }

    private static string Short(string id) => id[..Math.Min(8, id.Length)];
}
