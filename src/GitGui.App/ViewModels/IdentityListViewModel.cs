using System.Collections.ObjectModel;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Application.Identity;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>A saved or suggested identity in the list: "hubot", "hubot &lt;…&gt;", "GitHub via github.com-hubot".</summary>
public sealed class IdentityItem(SavedIdentity identity, ICommand edit, ICommand remove)
{
    public SavedIdentity Identity { get; } = identity;

    public string Label => Identity.Label;

    public string Author => Identity.AuthorEmail.Length == 0
        ? "No email yet"
        : $"{(Identity.AuthorName.Length == 0 ? IdentityText.NoAuthor : Identity.AuthorName)} <{Identity.AuthorEmail}>";

    public string Routes => Identity.Routes.Count == 0 ? "No connections" : string.Join(" · ", Identity.Routes);

    /// <summary>Edit a saved identity; review a suggestion.</summary>
    public ICommand EditCommand { get; } = edit;

    /// <summary>Forget a saved identity; dismiss a suggestion.</summary>
    public ICommand RemoveCommand { get; } = remove;
}

/// <summary>
/// The body of Settings → "Identities…": the saved list with Add, Edit and
/// Remove, and while the list is empty the identities the app can detect, each confirmed in the editor before it is
/// saved. One dialog: the editor replaces the list while it is open.
/// </summary>
public sealed partial class IdentityListViewModel : ObservableObject
{
    private readonly ISavedIdentitiesWorkflow _workflow;
    private readonly Action<Exception> _report;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEditing), nameof(IsListing))]
    private IdentityEditForm? _editor;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private bool _isDetecting;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasMessage))]
    private string? _message;

    public IdentityListViewModel(ISavedIdentitiesWorkflow workflow, Action<Exception> report)
    {
        _workflow = workflow;
        _report = report;
        AddCommand = new RelayCommand(() => Editor = Form("New identity", new SavedIdentity("", "", "", [])));
        Refresh();
    }

    public ObservableCollection<IdentityItem> Items { get; } = new();

    public ObservableCollection<IdentityItem> Suggestions { get; } = new();

    public bool IsEditing => Editor is not null;

    public bool IsListing => Editor is null;

    public bool HasItems => Items.Count > 0;

    public bool HasSuggestions => Suggestions.Count > 0;

    public bool IsEmpty => Items.Count == 0 && Suggestions.Count == 0 && !IsDetecting;

    public bool HasMessage => Message is not null;

    public IRelayCommand AddCommand { get; }

    /// <summary>Offers detected identities while nothing is saved (the first time); never saves them.</summary>
    public async Task DetectAsync()
    {
        if (Items.Count > 0)
        {
            return;
        }

        IsDetecting = true;
        try
        {
            foreach (var suggestion in await _workflow.DetectAsync())
            {
                Suggestions.Add(new IdentityItem(suggestion, new RelayCommand(() => Review(suggestion)), new RelayCommand(() => Dismiss(suggestion))));
            }
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            Message = $"Couldn't look for identities: {exception.Message}";
        }
        finally
        {
            IsDetecting = false;
            RaiseLists();
        }
    }

    private void Review(SavedIdentity suggestion) => Editor = Form($"Suggested: {suggestion.Label}", suggestion, suggestion: suggestion);

    private void Dismiss(SavedIdentity suggestion)
    {
        var item = Suggestions.FirstOrDefault(candidate => ReferenceEquals(candidate.Identity, suggestion));
        if (item is not null)
        {
            Suggestions.Remove(item);
        }

        RaiseLists();
    }

    private IdentityEditForm Form(string title, SavedIdentity start, SavedIdentity? original = null, SavedIdentity? suggestion = null) =>
        new(title, start, SaveAsync, () => Editor = null, _report) { Original = original, Suggestion = suggestion };

    private async Task SaveAsync(IdentityEditForm form)
    {
        var result = await _workflow.SaveAsync(form.Original, form.Build());
        if (result.Refused)
        {
            form.Problem = result.Warning;
            return;
        }

        Message = result.Warning;
        if (result.Changed && form.Suggestion is { } suggestion)
        {
            Dismiss(suggestion);
        }

        Editor = null;
        Refresh();
    }

    private async Task RemoveAsync(SavedIdentity identity)
    {
        var result = await _workflow.RemoveAsync(identity);
        Message = result.Warning;
        Refresh();
    }

    private void Refresh()
    {
        Items.Clear();
        foreach (var identity in _workflow.Identities)
        {
            Items.Add(new IdentityItem(
                identity,
                new RelayCommand(() => Editor = Form($"Edit {identity.Label}", identity, original: identity)),
                new AsyncActionCommand(_ => RemoveAsync(identity), _report)));
        }

        RaiseLists();
    }

    private void RaiseLists()
    {
        OnPropertyChanged(nameof(HasItems));
        OnPropertyChanged(nameof(HasSuggestions));
        OnPropertyChanged(nameof(IsEmpty));
    }
}
