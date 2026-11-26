using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>
/// The body of the Add to group, New group and Rename dialogs: a group dropdown ending
/// in "New group…" (Add only), and a name box when a new name is needed. Names follow <see cref="RepositoryGroupText.NameProblem"/>;
/// the workflow still checks them when saving.
/// </summary>
public sealed partial class RepositoryGroupForm : ObservableObject
{
    public const string NewGroupChoice = "New group…";

    private readonly IReadOnlyList<RepositoryGroup> _groups;
    private readonly string? _renaming;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsNaming), nameof(Problem), nameof(HasProblem), nameof(CanSave))]
    private string _choice;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Problem), nameof(HasProblem), nameof(CanSave))]
    private string _name;

    /// <param name="groups">The groups now, for the dropdown and the "already exists" check.</param>
    /// <param name="choosing">Offer the existing groups (Add to group); otherwise only a name is asked for.</param>
    /// <param name="renaming">The group being renamed: its name is prefilled and stays allowed (a change of case).</param>
    public RepositoryGroupForm(IReadOnlyList<RepositoryGroup> groups, bool choosing, string? renaming = null)
    {
        _groups = groups;
        _renaming = renaming;
        _name = renaming ?? string.Empty;
        Choices = choosing && groups.Count > 0 ? [.. groups.Select(group => group.Name), NewGroupChoice] : [];
        _choice = Choices.FirstOrDefault() ?? NewGroupChoice;
        SubmitCommand = new RelayCommand(() =>
        {
            if (CanSave)
            {
                Submitted?.Invoke(this, EventArgs.Empty);
            }
        });
    }

    /// <summary>Enter in the name box, when the name can be used.</summary>
    public event EventHandler? Submitted;

    public IReadOnlyList<string> Choices { get; }

    public bool ShowsChoices => Choices.Count > 0;

    /// <summary>A name is asked for: there is no dropdown, or "New group…" is chosen in it.</summary>
    public bool IsNaming => !ShowsChoices || Choice == NewGroupChoice;

    /// <summary>The existing group chosen, or null when a new name is used.</summary>
    public string? ChosenGroup => IsNaming ? null : Choice;

    /// <summary>Why the typed name cannot be used; null while the box is empty (that only disables saving).</summary>
    public string? Problem => IsNaming && Name.Trim().Length > 0 ? RepositoryGroupText.NameProblem(_groups, Name, _renaming) : null;

    public bool HasProblem => Problem is not null;

    public bool CanSave => !IsNaming || (RepositoryGroupText.NameProblem(_groups, Name, _renaming) is null && Name.Trim() != _renaming);

    public IRelayCommand SubmitCommand { get; }

    /// <summary>A dialog around <paramref name="form"/>; its primary button is enabled while the form can save, and Enter saves.</summary>
    public static DialogViewModel Dialog(string title, string? subtitle, RepositoryGroupForm form, string action)
    {
        var dialog = new DialogViewModel(title) { Subtitle = subtitle, Body = form };
        form.PropertyChanged += (_, _) => dialog.RefreshButtons();
        form.Submitted += (_, _) => dialog.Close(DialogViewModel.Confirmed);
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton(action, DialogViewModel.Confirmed, DialogButtonKind.Primary, () => form.CanSave);
        return dialog;
    }
}
