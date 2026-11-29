using GitGui.App.Commands;
using GitGui.Application.Hosting;
using GitGui.Domain.Hosting;

namespace GitGui.App.ViewModels;

/// <summary>
/// The Browse panel's account choice: the saved identities' GitHub accounts, or, when none is saved, the ones detection
/// suggests (read when the panel first opens), which can be saved from here.
/// </summary>
public sealed class HostingAccountsViewModel : ViewModelBase
{
    private readonly IRemoteRepositoryWorkflow _workflow;
    private IReadOnlyList<HostingAccount> _list;
    private HostingAccount? _account;
    private bool _isDetecting;
    private bool _searched;
    private string? _message;

    public HostingAccountsViewModel(IRemoteRepositoryWorkflow workflow, Action<Exception> report)
    {
        _workflow = workflow;
        _list = workflow.Accounts;
        SaveCommand = new AsyncActionCommand(_ => SaveAsync(), report, _ => CanSave);
    }

    /// <summary>Raised when the user (or opening the panel) picks another account; not when saving swaps in the saved one.</summary>
    public event EventHandler? AccountChanged;

    public IReadOnlyList<HostingAccount> List => _list;

    public bool HasAccounts => _list.Count > 0;

    public bool IsDetecting => _isDetecting;

    /// <summary>Nothing saved and nothing detected: the panel says how to add an identity.</summary>
    public bool ShowsNoAccounts => _searched && !_isDetecting && !HasAccounts;

    public HostingAccount? Account
    {
        get => _account;
        set
        {
            if (SetField(ref _account, value))
            {
                Raise(nameof(CanSave));
                SaveCommand.RaiseCanExecuteChanged();
                AccountChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>The chosen account was detected, not saved: "Save identity" saves it.</summary>
    public bool CanSave => _account is { IsDetected: true };

    /// <summary>What saving did: "Saved continuum as an identity." or why it was not saved.</summary>
    public string? Message => _message;

    public bool HasMessage => _message is not null;

    public AsyncActionCommand SaveCommand { get; }

    /// <summary>The panel opened: detect accounts if none is saved (once), then choose the first.</summary>
    public async Task OpenAsync()
    {
        if (!HasAccounts && !_searched)
        {
            SetDetecting(true);
            try
            {
                _list = await _workflow.DetectAccountsAsync();
            }
            finally
            {
                _searched = true;
                SetDetecting(false);
                Raise(nameof(List));
                Raise(nameof(HasAccounts));
            }
        }

        _searched = true;
        Raise(nameof(ShowsNoAccounts));
        if (_account is null && HasAccounts)
        {
            Account = _list[0];
        }
    }

    // The saved accounts come first; detected ones not saved yet stay after them. The selection moves to the saved
    // account with the same route without reading its repositories again.
    private async Task SaveAsync()
    {
        if (_account is not { IsDetected: true } account)
        {
            return;
        }

        var problem = await _workflow.SaveAsync(account);
        if (problem is null)
        {
            var saved = _workflow.Accounts;
            _list = [.. saved, .. _list.Where(item => item.IsDetected && !saved.Any(item.SameRoute) && item.Label != account.Label)];
            _account = _list.FirstOrDefault(account.SameRoute) ?? _account;
            Raise(nameof(List));
            Raise(nameof(Account));
            Raise(nameof(CanSave));
            SaveCommand.RaiseCanExecuteChanged();
        }

        _message = problem is null ? $"Saved {account.Label} as an identity." : $"Not saved: {problem}";
        Raise(nameof(Message));
        Raise(nameof(HasMessage));
    }

    private void SetDetecting(bool detecting)
    {
        _isDetecting = detecting;
        Raise(nameof(IsDetecting));
        Raise(nameof(ShowsNoAccounts));
    }
}
