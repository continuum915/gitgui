using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Rebase;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The plan editor's preview: read again, debounced, whenever the plan changes; the
/// latest read wins. Nothing changes in the repository.
/// </summary>
public sealed class RebasePlanCheck : ObservableObject
{
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);

    private readonly Func<RebasePlan, CancellationToken, Task<RebasePlanRead<RebasePlanPreview>>> _read;
    private readonly Action<Exception> _report;
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private CancellationTokenSource? _loading;
    private string? _upstream;
    private int _steps;
    private RebasePlanCounts _counts = new(0, 0);

    public RebasePlanCheck(
        Func<RebasePlan, CancellationToken, Task<RebasePlanRead<RebasePlanPreview>>> read,
        Action<Exception> report,
        Func<TimeSpan, CancellationToken, Task>? delay = null)
    {
        _read = read;
        _report = report;
        _delay = delay ?? Task.Delay;
    }

    public RebasePlanPreview? Preview { get; private set; }

    public bool IsLoading { get; private set; }

    public bool IsUnchanged { get; private set; } = true;

    public string Summary => RebasePlanText.Summary(_counts, IsUnchanged);

    public string? StatusLine => IsLoading ? "Checking what the plan would do…" : Preview?.UnknownReason ?? ReadProblem;

    public string? ConflictLine => IsUnchanged ? null : RebasePlanText.Conflict(Preview, _steps);

    public IReadOnlyList<string> ConflictPaths => Preview?.StopsAt?.Paths ?? [];

    public string? EditNote => _counts.EditStops > 0 && !IsUnchanged
        ? "The preview assumes you change nothing at an edit stop."
        : null;

    public Callout? PushedCallout => IsUnchanged ? null : RebasePlanText.Pushed(Preview, _upstream) is { } text ? new Callout(CalloutKind.Warn, text) : null;

    public bool IsWarning => ConflictLine is not null || PushedCallout is not null;

    /// <summary>Why the preview could not be read, or null.</summary>
    public string? ReadProblem { get; private set; }

    /// <summary>Reads the preview of <paramref name="plan"/> after a short pause; an unchanged plan needs no read.</summary>
    public async Task RequestAsync(RebasePlan plan, string? upstream, bool unchanged)
    {
        _loading?.Cancel();
        var loading = _loading = new CancellationTokenSource();
        (_upstream, _steps, _counts, IsUnchanged) = (upstream, plan.Steps.Count, RebasePlanRules.Count(plan), unchanged);
        (Preview, ReadProblem, IsLoading) = (null, null, !unchanged);
        Changed();
        if (unchanged)
        {
            return;
        }

        try
        {
            await _delay(Debounce, loading.Token);
            var result = await _read(plan, loading.Token);
            if (!loading.IsCancellationRequested)
            {
                (Preview, ReadProblem, IsLoading) = (result.Value, result.Problem, false);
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
        foreach (var name in new[] { nameof(Preview), nameof(IsLoading), nameof(IsUnchanged), nameof(Summary), nameof(StatusLine), nameof(ConflictLine), nameof(ConflictPaths), nameof(EditNote), nameof(PushedCallout), nameof(IsWarning), nameof(ReadProblem) })
        {
            OnPropertyChanged(name);
        }
    }
}
