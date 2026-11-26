using CommunityToolkit.Mvvm.Input;

namespace GitGui.App.ViewModels;

/// <summary>A read-only line of a conflicted file, numbered as in the current side.</summary>
public sealed record ConflictLine(int Number, string Text);

/// <summary>
/// Lines both sides agree on, between conflict regions. A run longer than
/// <see cref="FoldAbove"/> lines shows only <see cref="Keep"/> lines next to each region, with a row that expands it.
/// </summary>
public sealed class ConflictContextViewModel : ViewModelBase
{
    public const int FoldAbove = 12;
    public const int Keep = 3;

    private readonly IReadOnlyList<ConflictLine> _lines;
    private readonly bool _afterRegion;
    private readonly bool _beforeRegion;
    private bool _expanded;

    public ConflictContextViewModel(IReadOnlyList<ConflictLine> lines, bool afterRegion, bool beforeRegion)
    {
        _lines = lines;
        _afterRegion = afterRegion;
        _beforeRegion = beforeRegion;
        _expanded = lines.Count <= FoldAbove;
        ExpandCommand = new RelayCommand(() =>
        {
            _expanded = true;
            Raise(string.Empty);
        });
    }

    public RelayCommand ExpandCommand { get; }

    public bool IsFolded => !_expanded;

    public IReadOnlyList<ConflictLine> Head => _expanded ? _lines : _afterRegion ? _lines.Take(Keep).ToArray() : [];

    public IReadOnlyList<ConflictLine> Tail => _expanded || !_beforeRegion ? [] : _lines.Skip(_lines.Count - Keep).ToArray();

    public string FoldText
    {
        get
        {
            var hidden = _lines.Count - Head.Count - Tail.Count;
            return hidden == 1 ? "… 1 unchanged line" : $"… {hidden} unchanged lines";
        }
    }

    /// <summary>The name of the expand row, unique per run, for tests and screen readers.</summary>
    public string ExpandName => $"Show lines {_lines[0].Number} to {_lines[^1].Number}";
}
