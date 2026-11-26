using System.Collections.ObjectModel;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The plan editor's rows and their rules: reordering, actions, folding (indent) and the prefilled group messages
///. Raises <see cref="Changed"/> after anything that changes the plan.
/// </summary>
public sealed class RebasePlanRows
{
    public event EventHandler? Changed;

    /// <summary>Raised when a row's action changes (its picker, a key or a preset), after <see cref="Changed"/>.</summary>
    public event EventHandler<RebasePlanRowViewModel>? ActionChanged;

    public ObservableCollection<RebasePlanRowViewModel> Rows { get; } = new();

    /// <summary>Replaces the rows, keeping the action and edited message of any commit that was already there.</summary>
    public void Reset(IEnumerable<RebasePlanRowViewModel> rows)
    {
        var old = Rows.ToDictionary(row => row.Commit.Id);
        foreach (var row in Rows)
        {
            row.PropertyChanged -= OnRowChanged;
        }

        Rows.Clear();
        foreach (var row in rows)
        {
            if (old.TryGetValue(row.Commit.Id, out var kept))
            {
                (row.Action, row.Message, row.MessageEdited) = (kept.Action, kept.Message, kept.MessageEdited);
            }

            row.PropertyChanged += OnRowChanged;
            Rows.Add(row);
        }

        Refresh();
    }

    /// <summary>Moves <paramref name="row"/> to <paramref name="index"/> (clamped).</summary>
    public void MoveTo(RebasePlanRowViewModel row, int index)
    {
        var from = Rows.IndexOf(row);
        var to = Math.Clamp(index, 0, Rows.Count - 1);
        if (from < 0 || from == to)
        {
            return;
        }

        Rows.Move(from, to);
        Refresh();
    }

    public void Move(RebasePlanRowViewModel row, int delta) => MoveTo(row, Rows.IndexOf(row) + delta);

    /// <summary>Sets an action; the row's change refreshes the plan (as a change from the row's own picker does).</summary>
    public static void SetAction(RebasePlanRowViewModel row, RebaseAction action) => row.Action = action;

    /// <summary>The row whose message <paramref name="row"/> ends up in: itself, or the row it folds into.</summary>
    public RebasePlanRowViewModel Head(RebasePlanRowViewModel row)
    {
        var steps = Steps();
        var index = Rows.IndexOf(row);
        return steps[index].Folds && RebasePlanRules.FoldTarget(steps, index) is >= 0 and var target ? Rows[target] : row;
    }

    /// <summary>Whether the group headed by <paramref name="head"/> ends with a new message (reworded, or squash rows folded in).</summary>
    public bool NeedsMessage(RebasePlanRowViewModel head) => RebasePlanRules.NeedsMessage(Steps(), Rows.IndexOf(head));

    /// <summary>The rows folded into <paramref name="head"/>.</summary>
    public IReadOnlyList<RebasePlanRowViewModel> Folded(RebasePlanRowViewModel head) =>
        RebasePlanRules.FoldedInto(Steps(), Rows.IndexOf(head)).Select(i => Rows[i]).ToList();

    public RebasePlan Plan(string startId, string headId)
    {
        var steps = Steps();
        return new RebasePlan(startId, headId, steps.Select((step, i) =>
            step.IsKept && !step.Folds && RebasePlanRules.NeedsMessage(steps, i) ? step with { Message = Rows[i].Message } : step).ToList());
    }

    /// <summary>Re-reads indents and prefilled messages after a change, then raises <see cref="Changed"/>.</summary>
    public void Refresh()
    {
        var steps = Steps();
        for (var i = 0; i < Rows.Count; i++)
        {
            var row = Rows[i];
            row.IsFolded = steps[i].Folds && RebasePlanRules.FoldTarget(steps, i) >= 0;
            if (!row.MessageEdited && steps[i].IsKept && !steps[i].Folds)
            {
                row.Message = Prefill(steps, i);
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void OnRowChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(RebasePlanRowViewModel.Action) && sender is RebasePlanRowViewModel row)
        {
            Refresh();
            ActionChanged?.Invoke(this, row);
        }
    }

    // A squash group's message: its own and each squash row's (fixup messages are left out, as Git does).
    private string Prefill(IReadOnlyList<RebasePlanStep> steps, int head) => RebasePlanRules.CombinedMessage(
        new[] { head }.Concat(RebasePlanRules.FoldedInto(steps, head).Where(i => steps[i].Action == RebaseAction.Squash))
            .Select(i => Rows[i].Commit.Message));

    private List<RebasePlanStep> Steps() => Rows.Select(row => new RebasePlanStep(row.Commit.Id, row.Action)).ToList();
}
