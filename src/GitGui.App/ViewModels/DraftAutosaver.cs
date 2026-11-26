using GitGui.Application.Commit;
using GitGui.Domain.App;

namespace GitGui.App.ViewModels;

/// <summary>Debounced draft persistence so typing never writes to disk on every keystroke.</summary>
public sealed class DraftAutosaver
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(500);

    private readonly ICommitDraftService _drafts;
    private CancellationTokenSource? _pending;
    private (string Root, CommitDraft Draft)? _unsaved;

    public DraftAutosaver(ICommitDraftService drafts)
    {
        _drafts = drafts;
    }

    public void Schedule(string repositoryRoot, CommitDraft draft)
    {
        _pending?.Cancel();
        _pending = new CancellationTokenSource();
        _unsaved = (repositoryRoot, draft);
        _ = SaveAfterDelayAsync(_pending.Token);
    }

    /// <summary>Writes any unsaved draft now (repository switch, window close). Waits briefly at most.</summary>
    public void Flush()
    {
        _pending?.Cancel();
        if (_unsaved is not { } unsaved)
        {
            return;
        }

        _unsaved = null;
        Task.Run(() => _drafts.SaveAsync(unsaved.Root, unsaved.Draft)).Wait(TimeSpan.FromSeconds(2));
    }

    private async Task SaveAfterDelayAsync(CancellationToken token)
    {
        try
        {
            await Task.Delay(Delay, token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        if (_unsaved is { } unsaved)
        {
            _unsaved = null;
            await _drafts.SaveAsync(unsaved.Root, unsaved.Draft);
        }
    }
}
