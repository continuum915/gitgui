using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The rename dialog's body: the new name (prefilled with the old one), a quick local check of it and the live command.
/// Git (check-ref-format) and the workflow still decide when renaming.
/// </summary>
public sealed partial class BranchRenameForm : ObservableObject
{
    private readonly IReadOnlyCollection<string> _others;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(NewName), nameof(Problem), nameof(HasProblem), nameof(CanRename), nameof(Command))]
    private string _name;

    /// <param name="oldName">The branch being renamed.</param>
    /// <param name="others">The other local branches' names, for the "already exists" check.</param>
    /// <param name="submit">Enter in the name box renames, when the name allows it.</param>
    public BranchRenameForm(string oldName, IReadOnlyCollection<string> others, Action submit)
    {
        OldName = oldName;
        _name = oldName;
        _others = others;
        SubmitCommand = new RelayCommand(() =>
        {
            if (CanRename)
            {
                submit();
            }
        });
    }

    public string OldName { get; }

    public string NewName => Name.Trim();

    public IRelayCommand SubmitCommand { get; }

    /// <summary>Why the typed name cannot be used, or null (an empty or unchanged name only disables Rename).</summary>
    public string? Problem => NewName switch
    {
        "" => null,
        var name when name == OldName => null,
        var name when !BranchNames.LooksValid(name) => $"'{name}' is not a valid branch name. Avoid spaces, '~', '^', ':', '?', '*', '[', '..', a leading '-', and a trailing '.' or '.lock'.",
        var name when _others.Contains(name) => $"A branch named '{name}' already exists. Choose another name.",
        _ => null
    };

    public bool HasProblem => Problem is not null;

    public bool CanRename => NewName.Length > 0 && NewName != OldName && Problem is null;

    /// <summary>Only the letter case changes, and no other branch has the new name in any case: the rename uses -M.</summary>
    public bool IsCaseOnly => BranchRename.IsCaseOnly(OldName, NewName)
        && !_others.Any(other => string.Equals(other, NewName, StringComparison.OrdinalIgnoreCase));

    public string Command => BranchRename.Command(OldName, NewName.Length > 0 ? NewName : "<new name>", IsCaseOnly);
}
