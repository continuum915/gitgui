using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What a blame run offers: clicking its hash selects that commit's row (or shows the commit
/// when the list does not have it), and its menu has Blame the parent, Show commit changes, Open in History and Copy commit
/// hash. Each command takes the run's <see cref="BlameRowViewModel"/>.
/// </summary>
public sealed class BlameActions
{
    private readonly FileHistoryViewModel _file;
    private readonly FileViewOptionsViewModel _options;
    private readonly BlameViewModel _blame;

    public BlameActions(FileHistoryViewModel file, FileViewOptionsViewModel options, BlameViewModel blame)
    {
        _file = file;
        _options = options;
        _blame = blame;
        ShowCommitCommand = new RelayCommand<BlameRowViewModel?>(row => ShowCommit(row!), row => row is not null);
        BlameParentCommand = new RelayCommand<BlameRowViewModel?>(row => _blame.BlameParent(row!.Commit, row.Line.OriginalNumber), row => row?.Commit.HasPrevious == true);
        ShowChangesCommand = new RelayCommand<BlameRowViewModel?>(ShowChanges, row => row is not null);
        OpenInHistoryCommand = new RelayCommand<BlameRowViewModel?>(row => _file.RequestReveal(row!.Commit.Id), row => row is { IsUncommitted: false });
        CopyHashCommand = new RelayCommand<BlameRowViewModel?>(row => CopyRequested?.Invoke(this, row!.Commit.Id), row => row is { IsUncommitted: false });
    }

    /// <summary>Raised with a full commit id for the view to put on the clipboard.</summary>
    public event EventHandler<string>? CopyRequested;

    /// <summary>The run's hash: selects that commit's row, keeping the current Diff or Blame view.</summary>
    public IRelayCommand<BlameRowViewModel?> ShowCommitCommand { get; }

    /// <summary>Disabled on a root or boundary commit ("This commit added these lines").</summary>
    public IRelayCommand<BlameRowViewModel?> BlameParentCommand { get; }

    /// <summary>As the hash click, with the main pane on Diff.</summary>
    public IRelayCommand<BlameRowViewModel?> ShowChangesCommand { get; }

    public IRelayCommand<BlameRowViewModel?> OpenInHistoryCommand { get; }

    public IRelayCommand<BlameRowViewModel?> CopyHashCommand { get; }

    /// <summary>The Blame the parent menu item's tooltip for a run.</summary>
    public static string ParentTooltip(BlameRowViewModel? row) =>
        row?.Commit.HasPrevious == true ? "Blame the file as it was just before this commit" : BlameText.AddedHere;

    private void ShowCommit(BlameRowViewModel row)
    {
        if (row.IsUncommitted)
        {
            _file.SelectedRow = _file.Rows.FirstOrDefault(r => r.IsUncommitted) ?? _file.SelectedRow;
            return;
        }

        var commit = row.Commit;
        var summary = new GitCommitSummary(commit.Id, commit.Summary, commit.Author, commit.AuthorTime, []);
        var fallback = new FileRevisionRowViewModel(new FileRevision(summary, new GitCommitFile(commit.Path, null, GitFileState.Modified)), commit.Path, DateTimeOffset.Now);
        _file.ShowCommit(commit.Id, fallback);
    }

    private void ShowChanges(BlameRowViewModel? row)
    {
        ShowCommit(row!);
        _options.ShowDiffCommand.Execute(null);
    }
}
