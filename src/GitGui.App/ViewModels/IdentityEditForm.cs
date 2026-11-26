using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.Domain.Identity;

namespace GitGui.App.ViewModels;

/// <summary>One way an identity reaches a service, as the form edits it: a service, then an SSH host alias or an HTTPS user.</summary>
public sealed partial class IdentityRouteForm : ObservableObject
{
    [ObservableProperty]
    private string _service;

    [ObservableProperty]
    private string _sshHostAlias;

    [ObservableProperty]
    private string _httpsUserName;

    public IdentityRouteForm(IdentityRoute route, Action<IdentityRouteForm> remove)
    {
        _service = route.Service;
        _sshHostAlias = route.SshHostAlias ?? "";
        _httpsUserName = route.HttpsUserName ?? "";
        RemoveCommand = new RelayCommand(() => remove(this));
    }

    public IRelayCommand RemoveCommand { get; }

    public IdentityRoute Build() => new(Service, SshHostAlias, HttpsUserName);
}

/// <summary>
/// The Identities page's editor: label, author and the connections, for a new identity, a saved one or a
/// suggestion. Save asks the list to check and keep it; a refusal shows in <see cref="Problem"/> and the form stays open.
/// </summary>
public sealed partial class IdentityEditForm : ObservableObject
{
    [ObservableProperty]
    private string _label;

    [ObservableProperty]
    private string _authorName;

    [ObservableProperty]
    private string _authorEmail;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasProblem))]
    private string? _problem;

    public IdentityEditForm(string title, SavedIdentity start, Func<IdentityEditForm, Task> save, Action cancel, Action<Exception> report)
    {
        Title = title;
        _label = start.Label;
        _authorName = start.AuthorName;
        _authorEmail = start.AuthorEmail;
        foreach (var route in start.Routes.DefaultIfEmpty(new IdentityRoute("GitHub", null, null)))
        {
            Routes.Add(new IdentityRouteForm(route, item => Routes.Remove(item)));
        }

        SaveCommand = new AsyncActionCommand(_ => save(this), report);
        CancelCommand = new RelayCommand(cancel);
        AddRouteCommand = new RelayCommand(() => Routes.Add(new IdentityRouteForm(new IdentityRoute("", null, null), item => Routes.Remove(item))));
    }

    /// <summary>"New identity", "Edit hubot", "Suggested: hubot".</summary>
    public string Title { get; }

    /// <summary>The saved identity this form replaces; null for a new one or a suggestion.</summary>
    public SavedIdentity? Original { get; init; }

    /// <summary>The suggestion this form confirms; it leaves the suggestions once saved.</summary>
    public SavedIdentity? Suggestion { get; init; }

    public ObservableCollection<IdentityRouteForm> Routes { get; } = new();

    /// <summary>The Service box's hint: the names the app recognises, or any host name.</summary>
    public static string ServicesTip { get; } = $"{string.Join(", ", HostingServices.Names)}, or a host name";

    public bool HasProblem => Problem is not null;

    public AsyncActionCommand SaveCommand { get; }

    public IRelayCommand CancelCommand { get; }

    public IRelayCommand AddRouteCommand { get; }

    public SavedIdentity Build() => new(Label, AuthorName, AuthorEmail, [.. Routes.Select(route => route.Build())]);
}
