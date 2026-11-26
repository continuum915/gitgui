using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>A remote-tracking branch the upstream dialog offers.</summary>
public sealed partial class BranchUpstreamOption : ObservableObject
{
    [ObservableProperty]
    private bool _isSelected;

    public BranchUpstreamOption(GitBranch branch, bool isTracked)
    {
        Branch = branch;
        IsTracked = isTracked;
    }

    public GitBranch Branch { get; }

    public string Name => Branch.Name;

    /// <summary>The branch tracks this one now.</summary>
    public bool IsTracked { get; }

    public string Detail => IsTracked ? "tracked now" : Branch.TipSubject;
}

/// <summary>The offered remote branches of one remote, under its name.</summary>
public sealed record BranchUpstreamGroup(string Remote, IReadOnlyList<BranchUpstreamOption> Options);

/// <summary>
/// The upstream dialog's body: what the branch tracks now, and a filter over the
/// remote-tracking branches already listed, grouped by remote, the one with the branch's own short name first. Only an existing
/// remote branch can be chosen; a local upstream set elsewhere shows read-only and can only be stopped.
/// </summary>
public sealed partial class BranchUpstreamForm : ObservableObject
{
    private readonly IReadOnlyList<BranchUpstreamOption> _all;

    [ObservableProperty]
    private string _filter = string.Empty;

    /// <param name="branch">The local branch whose upstream changes.</param>
    /// <param name="remoteBranches">The remote-tracking branches from the branch list.</param>
    /// <param name="submit">Enter in the filter sets the upstream, when something new is chosen.</param>
    public BranchUpstreamForm(GitBranch branch, IEnumerable<GitBranch> remoteBranches, Action submit)
    {
        Branch = branch;
        _all = remoteBranches
            .Where(remote => remote.IsRemote)
            .OrderBy(remote => remote.ShortName == branch.Name ? 0 : 1)
            .ThenBy(remote => remote.Remote, StringComparer.OrdinalIgnoreCase)
            .ThenBy(remote => remote.Name, StringComparer.OrdinalIgnoreCase)
            .Select(remote => new BranchUpstreamOption(remote, !branch.UpstreamGone && remote.Name == branch.Upstream))
            .ToList();
        ChooseCommand = new RelayCommand<BranchUpstreamOption>(Choose);
        SubmitCommand = new RelayCommand(() =>
        {
            if (CanSet)
            {
                submit();
            }
        });
        Groups = Grouped();
        Choose(_all.FirstOrDefault(option => option.IsTracked)
            ?? (branch.Upstream is null ? _all.FirstOrDefault(option => option.Branch.ShortName == branch.Name) : null));
    }

    public GitBranch Branch { get; }

    public IReadOnlyList<BranchUpstreamGroup> Groups { get; private set; }

    public BranchUpstreamOption? Selected { get; private set; }

    public IRelayCommand<BranchUpstreamOption> ChooseCommand { get; }

    public IRelayCommand SubmitCommand { get; }

    public bool HasRemoteBranches => _all.Count > 0;

    public bool HasNoMatch => HasRemoteBranches && Groups.Count == 0;

    /// <summary>The upstream is a local branch (<c>branch.&lt;name&gt;.remote = .</c>, set outside the app): shown, not offered.</summary>
    public bool IsLocalUpstream => Branch is { Upstream: { } upstream, UpstreamGone: false } && _all.All(option => option.Name != upstream);

    /// <summary>"Tracks origin/x · 2 ahead, 1 behind", the gone text, the local text, or "Tracks nothing".</summary>
    public string CurrentLine => Branch switch
    {
        { Upstream: null } => "Tracks nothing",
        { UpstreamGone: true, Upstream: var gone } => $"Tracks {gone}, which no longer exists",
        { Upstream: var local } when IsLocalUpstream => $"Tracks the local branch {local}. Only remote branches can be chosen here; Stop tracking removes it.",
        { Upstream: var upstream, Ahead: var ahead, Behind: var behind } => $"Tracks {upstream} · {Distance(ahead, behind)}"
    };

    /// <summary>A remote branch other than the one tracked now is chosen.</summary>
    public bool CanSet => Selected is { IsTracked: false };

    public bool CanStop => Branch.Upstream is not null;

    /// <summary>The command Set upstream runs, or Stop tracking's when nothing can be chosen.</summary>
    public string? Command => Selected is { } option
        ? $"git branch --set-upstream-to={option.Name} -- {Branch.Name}"
        : CanStop ? $"git branch --unset-upstream -- {Branch.Name}" : null;

    private static string Distance(int ahead, int behind) => (ahead, behind) switch
    {
        (0, 0) => "up to date",
        (_, 0) => $"{ahead} ahead",
        (0, _) => $"{behind} behind",
        _ => $"{ahead} ahead, {behind} behind"
    };

    partial void OnFilterChanged(string value)
    {
        Groups = Grouped();
        OnPropertyChanged(nameof(Groups));
        OnPropertyChanged(nameof(HasNoMatch));
        var shown = Groups.SelectMany(group => group.Options).ToList();
        if (Selected is null || !shown.Contains(Selected))
        {
            Choose(shown.FirstOrDefault(option => option.Name == value.Trim()) ?? shown.FirstOrDefault());
        }
    }

    private IReadOnlyList<BranchUpstreamGroup> Grouped() =>
        _all.Where(option => BranchFilterViewModel.Matches(option.Name, Filter.Trim()))
            .GroupBy(option => option.Branch.Remote ?? string.Empty)
            .Select(group => new BranchUpstreamGroup(group.Key, group.ToList()))
            .ToList();

    private void Choose(BranchUpstreamOption? option)
    {
        if (Selected is not null)
        {
            Selected.IsSelected = false;
        }

        Selected = option;
        if (option is not null)
        {
            option.IsSelected = true;
        }

        OnPropertyChanged(nameof(Selected));
        OnPropertyChanged(nameof(CanSet));
        OnPropertyChanged(nameof(Command));
    }
}
