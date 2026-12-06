using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// History's filter box: the text typed, turned into a <see cref="HistoryQuery"/> once typing pauses, and the line saying how
/// many commits match. Session state: never saved, and cleared when another repository opens.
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

    public HistoryFilterViewModel() => ClearCommand = new RelayCommand(Clear);

    /// <summary>Raised on the UI context when <see cref="Query"/> changed and History should list again.</summary>
    public event EventHandler? Changed;

    /// <summary>Waits between the last keystroke and the search; tests replace it.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; set; } = Task.Delay;

    /// <summary>Today, for since: and until:; tests replace it.</summary>
    public Func<DateOnly> Today { get; set; } = () => DateOnly.FromDateTime(DateTime.Now);

    public RelayCommand ClearCommand { get; }

    public string Text
    {
        get => _text;
        set
        {
            if (SetField(ref _text, value ?? string.Empty))
            {
                _ = ApplyAfterPauseAsync();
            }
        }
    }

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
        Query = HistoryQuery.Empty;
        (Matches, Problem) = (null, null);
    }

    /// <summary>A filter from one repository is not carried into another: another session clears it.</summary>
    public void Follow(Guid sessionId)
    {
        if (_sessionId is { } previous && previous != sessionId)
        {
            Reset();
        }

        _sessionId = sessionId;
    }

    /// <summary>Updates the match line after History listed <paramref name="count"/> commits.</summary>
    public void Listed(int count, bool hasMore) =>
        Matches = !IsFiltering ? null
            : count == 0 ? "No commits match."
            : hasMore ? $"{count}+ commits match"
            : count == 1 ? "1 commit matches" : $"{count} commits match";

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

        if (waiting.IsCancellationRequested || IsDisposed)
        {
            return;
        }

        var (query, problem) = HistoryFilterText.Parse(_text, Today());
        Problem = problem;
        if (problem is null && query != _query)
        {
            Query = query;
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    protected override void OnDisposed() => _waiting?.Cancel();
}
