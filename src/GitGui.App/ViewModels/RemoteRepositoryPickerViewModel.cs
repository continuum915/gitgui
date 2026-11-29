using System.Globalization;
using GitGui.App.Commands;
using GitGui.Application.Hosting;
using GitGui.Domain.Hosting;

namespace GitGui.App.ViewModels;

/// <summary>One repository in the Clone dialog's Browse list.</summary>
public sealed record RemoteRepositoryRow(RemoteRepository Remote)
{
    public string FullName => Remote.Repository.FullName;

    public string? Description => Remote.Repository.Description;

    public bool HasDescription => !string.IsNullOrWhiteSpace(Description);

    public bool IsPrivate => Remote.Repository.IsPrivate;

    public bool IsFork => Remote.Repository.IsFork;

    public bool IsArchived => Remote.Repository.IsArchived;

    public string Updated => "Updated " + Remote.Repository.UpdatedAt.ToLocalTime().ToString("d MMM yyyy", CultureInfo.InvariantCulture);

    public string CloneUrl => Remote.CloneUrl;

    /// <summary>Case-insensitive, on the name and the description.</summary>
    public bool Matches(string filter) =>
        filter.Length == 0
        || FullName.Contains(filter, StringComparison.OrdinalIgnoreCase)
        || (Description?.Contains(filter, StringComparison.OrdinalIgnoreCase) ?? false);
}

/// <summary>
/// The Clone dialog's Browse panel: a saved identity's GitHub account, its repositories (read when the panel opens or the
/// account changes, never before), a filter, and choosing one, which fills the clone URL with the account's route.
/// </summary>
public sealed class RemoteRepositoryPickerViewModel : ViewModelBase
{
    private readonly IRemoteRepositoryWorkflow _workflow;
    private readonly Action<string> _choose;
    private CancellationTokenSource? _loading;
    private HostingAccount? _account;
    private IReadOnlyList<RemoteRepositoryRow> _all = [];
    private IReadOnlyList<RemoteRepositoryRow> _rows = [];
    private RemoteRepositoryRow? _selected;
    private string _filter = string.Empty;
    private string? _problem;
    private bool _isLoading;

    /// <param name="choose">Receives the clone URL of the chosen repository.</param>
    public RemoteRepositoryPickerViewModel(IRemoteRepositoryWorkflow workflow, Action<string> choose, Action<Exception> report)
    {
        _workflow = workflow;
        _choose = choose;
        Accounts = workflow.Accounts;
        RefreshCommand = new AsyncActionCommand(_ => LoadAsync(), report, _ => _account is not null && !_isLoading);
    }

    public IReadOnlyList<HostingAccount> Accounts { get; }

    public bool HasAccounts => Accounts.Count > 0;

    /// <summary>"Add a GitHub route to a saved identity…" when there is no account to browse.</summary>
    public bool ShowsNoAccounts => !HasAccounts;

    /// <summary>Choosing another account reads its repositories.</summary>
    public HostingAccount? Account
    {
        get => _account;
        set
        {
            if (SetField(ref _account, value))
            {
                _ = LoadAndReportAsync();
            }
        }
    }

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetField(ref _filter, value ?? string.Empty))
            {
                Show();
            }
        }
    }

    public IReadOnlyList<RemoteRepositoryRow> Rows => _rows;

    /// <summary>Choosing a row fills the clone URL.</summary>
    public RemoteRepositoryRow? Selected
    {
        get => _selected;
        set
        {
            if (SetField(ref _selected, value) && value is not null)
            {
                _choose(value.CloneUrl);
            }
        }
    }

    public bool IsLoading => _isLoading;

    public string? Problem => _problem;

    public bool HasProblem => _problem is not null;

    /// <summary>"12 repositories", "3 of 12 repositories", "No repositories", or nothing while loading or failed.</summary>
    public string Status => _isLoading || _problem is not null || _account is null ? string.Empty
        : _all.Count == 0 ? "This account owns no repositories."
        : _rows.Count == _all.Count ? Count(_all.Count)
        : $"{_rows.Count} of {Count(_all.Count)}";

    /// <summary>Reads the account's repositories again (after signing in, or to pick up a new one).</summary>
    public AsyncActionCommand RefreshCommand { get; }

    /// <summary>The panel opened: the first account's repositories are read, once.</summary>
    public void Open()
    {
        if (_account is null && HasAccounts)
        {
            Account = Accounts[0];
        }
    }

    private static string Count(int count) => count == 1 ? "1 repository" : $"{count} repositories";

    private async Task LoadAndReportAsync()
    {
        try
        {
            await LoadAsync();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetResult([], exception.Message);
        }
    }

    // A newer read (another account, Refresh) cancels the one before; only the newest result is shown.
    private async Task LoadAsync()
    {
        if (_account is not { } account)
        {
            return;
        }

        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        SetLoading(true);
        try
        {
            var list = await _workflow.ListAsync(account, loading.Token);
            if (ReferenceEquals(loading, _loading))
            {
                SetResult([.. list.Repositories.Select(remote => new RemoteRepositoryRow(remote))], list.Problem);
            }
        }
        catch (OperationCanceledException) when (loading.IsCancellationRequested)
        {
        }
        finally
        {
            if (ReferenceEquals(loading, _loading))
            {
                SetLoading(false);
            }
        }
    }

    private void SetLoading(bool loading)
    {
        _isLoading = loading;
        if (loading)
        {
            SetResult([], null);
        }

        Raise(nameof(IsLoading));
        Raise(nameof(Status));
        RefreshCommand.RaiseCanExecuteChanged();
    }

    private void SetResult(IReadOnlyList<RemoteRepositoryRow> rows, string? problem)
    {
        _all = rows;
        _problem = problem;
        Raise(nameof(Problem));
        Raise(nameof(HasProblem));
        Show();
    }

    private void Show()
    {
        _rows = [.. _all.Where(row => row.Matches(_filter.Trim()))];
        _selected = null;
        Raise(nameof(Rows));
        Raise(nameof(Selected));
        Raise(nameof(Status));
    }

    protected override void OnDisposed()
    {
        _loading?.Cancel();
        _loading = null;
    }
}
