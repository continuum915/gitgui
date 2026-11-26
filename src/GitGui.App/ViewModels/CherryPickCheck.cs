using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.CommitActions;
using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The cherry-pick dialog's conflict preview: the ticked commits replayed onto
/// HEAD with the rebase simulation, read again (debounced) whenever the ticks change; the latest read wins.
/// </summary>
public sealed class CherryPickCheck : ObservableObject
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly Func<CherryPickPreview, IReadOnlyList<string>, CancellationToken, Task<CherryPickRead>> _read;
    private readonly Action<Exception> _report;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _loading;
    private int _count;

    public CherryPickCheck(
        Func<CherryPickPreview, IReadOnlyList<string>, CancellationToken, Task<CherryPickRead>> read,
        Action<Exception> report,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _read = read;
        _report = report;
        _delay = delay ?? Task.Delay;
    }

    /// <summary>The simulated pick of the ticked commits; null while none is ticked or the read is running.</summary>
    public CherryPickPreview? Preview { get; private set; }

    public bool IsLoading { get; private set; }

    /// <summary>Why the preview could not be read, or null.</summary>
    public string? ReadProblem { get; private set; }

    /// <summary>"Stops at commit 2 of 3 (…) with conflicts in 2 files", "No conflicts expected", or why there is no prediction.</summary>
    public string? Line => _count == 0 ? null
        : IsLoading ? "Checking for conflicts…"
        : ReadProblem ?? Text(Preview, _count);

    public bool HasConflict => Preview?.StopsAt is not null;

    public bool IsClean => _count > 0 && !IsLoading && ReadProblem is null && Preview is { StopsAt: null, UnknownReason: null };

    /// <summary>The conflicted paths of the first stop, with "and N more" past <see cref="MergePreviewText.PathLimit"/>.</summary>
    public IReadOnlyList<string> ConflictPaths
    {
        get
        {
            var paths = Preview?.StopsAt?.Paths ?? [];
            return paths.Count <= MergePreviewText.PathLimit ? paths : [.. paths.Take(MergePreviewText.PathLimit), $"and {paths.Count - MergePreviewText.PathLimit} more"];
        }
    }

    /// <summary>What the preview says for <paramref name="preview"/> with <paramref name="count"/> ticked commits.</summary>
    public static string Text(CherryPickPreview? preview, int count) => preview switch
    {
        { StopsAt: { } stop } => $"Stops at commit {stop.Step} of {count} ({stop.Commit.Subject}) with conflicts in {MergeMessages.Count(stop.Paths.Count, "file")}"
            + (stop.Step < count ? ". Later commits may conflict too." : "."),
        { UnknownReason: { } reason } => reason,
        _ => "No conflicts expected"
    };

    /// <summary>Reads the simulated pick of <paramref name="ticked"/> after a short pause; with none ticked there is nothing to read.</summary>
    public async Task RequestAsync(CherryPickPreview? candidates, IReadOnlyList<string> ticked)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        _count = candidates is null ? 0 : ticked.Count;
        (Preview, ReadProblem, IsLoading) = (null, null, _count > 0);
        Changed();
        if (_count == 0)
        {
            return;
        }

        try
        {
            await _delay(Debounce, loading.Token);
            var result = await _read(candidates!, ticked, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                (Preview, ReadProblem, IsLoading) = (result.Preview, result.Problem, false);
                Changed();
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception exception)
        {
            _report(exception);
        }
    }

    public void Cancel() => _loading?.Cancel();

    private void Changed()
    {
        foreach (var name in new[] { nameof(Preview), nameof(IsLoading), nameof(ReadProblem), nameof(Line), nameof(HasConflict), nameof(IsClean), nameof(ConflictPaths) })
        {
            OnPropertyChanged(name);
        }
    }
}
