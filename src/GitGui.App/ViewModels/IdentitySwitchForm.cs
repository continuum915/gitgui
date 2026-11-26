using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>A line of the switch dialog's change list: what changes ("user.email", "origin"), from what, to what or why not.</summary>
public sealed record SwitchRow(string Label, string From, string To, bool IsChanged)
{
    public bool IsUnchanged => !IsChanged;
}

/// <summary>
/// The body of "Switch identity for …": the saved identity to switch to, then the
/// exact changes and commands for it, all in this repository's own config. A repository with no remote gets the URL form to
/// use when adding one.
/// </summary>
public sealed partial class IdentitySwitchForm : ObservableObject
{
    private readonly RepositoryIdentity _identity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Plan), nameof(Author), nameof(Remotes), nameof(Commands), nameof(UrlForms), nameof(HasChanges), nameof(NothingToDo), nameof(HasUrlForms))]
    private SavedIdentity? _selected;

    public IdentitySwitchForm(RepositoryIdentity identity, IReadOnlyList<SavedIdentity> choices)
    {
        _identity = identity;
        Choices = choices;
        // The identity the repository does not already use, so the first choice is a real switch.
        var current = IdentityMatch.For(identity, choices).Author;
        _selected = choices.FirstOrDefault(choice => !ReferenceEquals(choice, current)) ?? choices.FirstOrDefault();
    }

    public IReadOnlyList<SavedIdentity> Choices { get; }

    public bool HasChoices => Choices.Count > 0;

    public IdentitySwitchPlan? Plan => Selected is { } saved ? IdentitySwitchPlan.For(_identity, saved) : null;

    public IReadOnlyList<SwitchRow> Author => Plan is { } plan
        ? [.. plan.Author.Select(change => new SwitchRow(change.Key, change.From ?? "not set", change.To, true))]
        : [];

    public IReadOnlyList<SwitchRow> Remotes => Plan is { } plan
        ? [.. plan.Remotes.Select(remote => new SwitchRow(remote.Remote, remote.From, remote.To ?? $"unchanged · {remote.Reason}", remote.IsChanged))]
        : [];

    public string Commands => Plan is { } plan ? string.Join("\n", plan.Commands) : "";

    public bool HasChanges => Plan?.HasChanges == true;

    public bool NothingToDo => Plan is { HasChanges: false };

    public string NothingToDoText => $"This repository already commits and pushes as {Selected?.Label}.";

    /// <summary>Only for a repository with no remote: "For GitHub, use git@alias:&lt;owner&gt;/&lt;repo&gt;.git".</summary>
    public IReadOnlyList<UrlForm> UrlForms => _identity.Remotes.Count == 0 && Plan is { } plan ? plan.UrlForms : [];

    public bool HasUrlForms => UrlForms.Count > 0;

    partial void OnSelectedChanged(SavedIdentity? value) => OnPropertyChanged(nameof(NothingToDoText));
}
