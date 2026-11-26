using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// One commit in the cherry-pick dialog's list: a tick box, unless the commit is already in the current branch (dimmed,
/// "already in main") or a merge (marked).
/// </summary>
public sealed partial class CherryPickRow : ObservableObject
{
    [ObservableProperty]
    private bool _isTicked;

    public CherryPickRow(CherryPickCandidate candidate, string current, DateTimeOffset now)
    {
        Candidate = candidate;
        Age = RelativeAge.Short(candidate.Commit.AuthorDate, now);
        Note = candidate.AlreadyApplied ? $"already in {current}" : candidate.IsMerge ? "merge" : null;
        Tooltip = candidate.AlreadyApplied ? $"Its change is already in {current}, so there is nothing to pick"
            : candidate.IsMerge ? "Merge commits can't be cherry-picked here"
            : null;
    }

    public CherryPickCandidate Candidate { get; }

    public string Id => Candidate.Commit.Id;

    public string ShortId => Id.Length > 7 ? Id[..7] : Id;

    public string Subject => Candidate.Commit.Subject;

    public string Author => Candidate.Commit.AuthorName;

    public string Age { get; }

    public bool CanTick => Candidate.CanPick;

    public bool IsDimmed => !CanTick;

    /// <summary>"already in main" or "merge"; null for a commit that can be ticked.</summary>
    public string? Note { get; }

    public bool HasNote => Note is not null;

    /// <summary>Why the row cannot be ticked, or null.</summary>
    public string? Tooltip { get; }
}

/// <summary>
/// The cherry-pick dialog's commit list, newest first like History. Nothing is ticked on open; Select all new ticks every
/// row that can be. <see cref="Changed"/> fires on every tick, so the dialog re-reads the conflict preview.
/// </summary>
public sealed class CherryPickRows : ObservableObject
{
    public CherryPickRows()
    {
        SelectAllNewCommand = new RelayCommand(SelectAllNew, () => Rows.Any(row => row.CanTick && !row.IsTicked));
    }

    public event EventHandler? Changed;

    public IReadOnlyList<CherryPickRow> Rows { get; private set; } = [];

    public IRelayCommand SelectAllNewCommand { get; }

    /// <summary>The ticked commits' full ids, newest first.</summary>
    public IReadOnlyList<string> Ticked => Rows.Where(row => row.IsTicked).Select(row => row.Id).ToList();

    public bool HasRows => Rows.Count > 0;

    /// <summary>Shows <paramref name="preview"/>'s candidates, all unticked; null clears the list.</summary>
    public void Load(CherryPickPreview? preview, string current, DateTimeOffset now)
    {
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        Rows = preview?.Candidates.Select(candidate => new CherryPickRow(candidate, current, now)).ToList() ?? [];
        foreach (var row in Rows)
        {
            row.PropertyChanged += OnRowChanged;
        }

        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasRows));
        OnTicksChanged();
    }

    private void SelectAllNew()
    {
        foreach (var row in Rows.Where(row => row.CanTick))
        {
            row.PropertyChanged -= OnRowChanged;
            row.IsTicked = true;
            row.PropertyChanged += OnRowChanged;
        }

        OnTicksChanged();
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CherryPickRow.IsTicked))
        {
            if (sender is CherryPickRow { IsTicked: true, CanTick: false } row)
            {
                row.IsTicked = false; // a dimmed row never counts, whatever the view sends
                return;
            }

            OnTicksChanged();
        }
    }

    private void OnTicksChanged()
    {
        OnPropertyChanged(nameof(Ticked));
        SelectAllNewCommand.NotifyCanExecuteChanged();
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
