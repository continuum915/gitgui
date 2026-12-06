using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// History's filter box: the chips (finished prefixes) and the text typed, turned into a <see cref="HistoryQuery"/> once typing
/// pauses, and the line saying how many commits match. Session state: never saved, and cleared when another repository opens.
/// </summary>
public sealed class HistoryFilterViewModel : ViewModelBase
{
    public static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(300);

    private CancellationTokenSource? _waiting;
    private Guid? _sessionId;
    private string _text = string.Empty;
    private HistoryQuery _query = HistoryQuery.Empty;
    private string? _matches;
    private string? _problem;
    private HistoryBranchesOption _branches = HistoryBranchesOption.Current;

    public HistoryFilterViewModel()
    {
        ClearCommand = new RelayCommand(Clear);
        RemoveChipCommand = new RelayCommand<HistoryFilterChip>(chip => Remove(chip));
    }

    /// <summary>Raised on the UI context when <see cref="Query"/> changed and History should list again.</summary>
    public event EventHandler? Changed;

    /// <summary>Selects the commit when the text is a commit id that names one (true), instead of searching; set by History.</summary>
    public Func<string, CancellationToken, Task<bool>>? Jump { get; set; }

    /// <summary>Waits between the last keystroke and the search; tests replace it.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    /// <summary>
    /// Runs work after the text box's own update; the view posts it to the UI dispatcher, since a text box ignores its source
    /// changing while it pushes a value. Runs at once by default.
    /// </summary>
    public Action<Action> AfterInput { get; set; } = work => work();

    /// <summary>Today, for since: and until:; tests replace it.</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);

    public RelayCommand ClearCommand { get; }

    /// <summary>Removes one chip and searches again at once.</summary>
    public RelayCommand<HistoryFilterChip> RemoveChipCommand { get; }

    /// <summary>The finished prefixes, in the order typed; one per kind (a newer one replaces the older).</summary>
    public ObservableCollection<HistoryFilterChip> Chips { get; } = new();

    /// <summary>The text after the chips. A prefix followed by a space becomes a chip.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value ?? string.Empty))
            {
                AfterInput(TakeChips);

                _ = ApplyAfterPauseAsync();
            }
        }
    }

    /// <summary>The Branches dropdown: the current branch's history or every branch's. Not a filter; Clear keeps it.</summary>
    public HistoryBranchesOption Branches
    {
        get => _branches;
        set
        {
            if (value is not null && SetField(ref _branches, value))
            {
                _waiting?.Cancel();
                Apply();
            }
        }
    }

    /// <summary>True while there is anything to clear: chips or text.</summary>
    public bool HasInput => Chips.Count > 0 || _text.Length > 0;

    /// <summary>What the empty box says; nothing once chips fill it.</summary>
    public string Placeholder => Chips.Count > 0 ? string.Empty : "Search messages, author:, path:, since:, until: (Ctrl+F)";

    /// <summary>What History lists now.</summary>
    public HistoryQuery Query
    {
        get => _query;
        private set
        {
            if (SetField(ref _query, value))
            {
                Raise(nameof(IsFiltering));
                Raise(nameof(ShowsGraph));
            }
        }
    }

    public bool IsFiltering => _query.Filters;

    /// <summary>The graph's lanes are only right for an unfiltered list.</summary>
    public bool ShowsGraph => !_query.Filters;

    /// <summary>"38 commits match", "200+ commits match" while more pages remain, or null when not filtering.</summary>
    public string? Matches
    {
        get => _matches;
        private set => SetField(ref _matches, value);
    }

    /// <summary>Why the text can't be searched (a date that isn't understood), or null. The list stays as it was.</summary>
    public string? Problem
    {
        get => _problem;
        private set => SetField(ref _problem, value);
    }

    /// <summary>Backspace at the start of the text: removes the last chip. False when there is none.</summary>
    public bool RemoveLast() => Chips.Count > 0 && Remove(Chips[^1]);

    /// <summary>Empties the box and lists everything again at once.</summary>
    public void Clear()
    {
        Reset();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Empties the box without asking History to list again (the caller is about to).</summary>
    public void Reset()
    {
        _waiting?.Cancel();
        SetField(ref _text, string.Empty, nameof(Text));
        Chips.Clear();
        Raise(nameof(HasInput));
        Raise(nameof(Placeholder));
        Query = HistoryQuery.Empty with { Branches = _branches.Value };
        (Matches, Problem) = (null, null);
    }

    /// <summary>Switches the dropdown to All branches without asking History to list again (the caller is about to).</summary>
    public void ShowAllBranches()
    {
        SetField(ref _branches, HistoryBranchesOption.All, nameof(Branches));
        Query = _query with { Branches = HistoryBranches.All };
    }

    /// <summary>A filter from one repository is not carried into another: another session clears it.</summary>
    public void Follow(Guid sessionId)
    {
        if (_sessionId is { } previous && previous != sessionId)
        {
            Reset();
            SetField(ref _branches, HistoryBranchesOption.Current, nameof(Branches));
            Query = HistoryQuery.Empty;
        }

        _sessionId = sessionId;
    }

    /// <summary>Updates the match line after History listed <paramref name="count"/> commits.</summary>
    public void Listed(int count, bool hasMore) =>
        Matches = !IsFiltering ? null
            : count == 0 ? "No commits match."
            : hasMore ? $"{count}+ commits match"
            : count == 1 ? "1 commit matches" : $"{count} commits match";

    private bool Remove(HistoryFilterChip? chip)
    {
        if (chip is null || !Chips.Remove(chip))
        {
            return false;
        }

        Raise(nameof(HasInput));
        Raise(nameof(Placeholder));
        _waiting?.Cancel();
        Apply();
        return true;
    }

    private void TakeChips()
    {
        var (chips, rest) = HistoryFilterText.TakeChips(_text, Today());
        foreach (var chip in chips)
        {
            if (Chips.FirstOrDefault(existing => existing.Key == chip.Key) is { } older)
            {
                Chips.Remove(older);
            }

            Chips.Add(chip);
        }

        if (chips.Count > 0)
        {
            SetField(ref _text, rest, nameof(Text));
        }

        Raise(nameof(HasInput));
        Raise(nameof(Placeholder));
    }

    private async Task ApplyAfterPauseAsync()
    {
        _waiting?.Cancel();
        var waiting = _waiting = new CancellationTokenSource();
        try
        {
            await Delay(Pause, waiting.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        // A pasted commit id selects that commit; hex that names no commit is searched for as words.
        if (waiting.IsCancellationRequested || IsDisposed || (Chips.Count == 0 && Jump is { } jump && await jump(_text, waiting.Token)))
        {
            return;
        }

        Apply();
    }

    // Chips first, then the words: the box as one text.
    private void Apply()
    {
        var text = string.Join(' ', Chips.Select(chip => chip.Token).Append(_text));
        var (parsed, problem) = HistoryFilterText.Parse(text, Today());
        var query = parsed with { Branches = _branches.Value };
        Problem = problem;
        if (problem is null && query != _query)
        {
            Query = query;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnDisposed() => _waiting?.Cancel();
}
