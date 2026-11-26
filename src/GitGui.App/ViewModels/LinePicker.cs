namespace GitGui.App.ViewModels;

/// <summary>Whether one + or - line of a Changes diff is ticked. Lives on the line's row data, so it survives scrolling.</summary>
public sealed class LineMark : ViewModelBase
{
    private bool _isSelected;

    public bool IsSelected
    {
        get => _isSelected;
        set => SetField(ref _isSelected, value);
    }
}

/// <summary>How many lines of one hunk are ticked, and the header button's text while some are ("Stage 2 lines").</summary>
public sealed class HunkPicks : ViewModelBase
{
    private int _count;
    private string _label = string.Empty;

    public int Count
    {
        get => _count;
        private set
        {
            if (SetField(ref _count, value))
            {
                Raise(nameof(HasSelection));
                Raise(nameof(HasNone));
            }
        }
    }

    public bool HasSelection => _count > 0;

    public bool HasNone => _count == 0;

    public string Label
    {
        get => _label;
        private set => SetField(ref _label, value);
    }

    internal void Set(int count, string verb)
    {
        Count = count;
        Label = $"{verb} {count} {(count == 1 ? "line" : "lines")}";
    }
}

/// <summary>
/// The ticked lines, always within one hunk: ticking a line in another hunk clears the old selection. Shift+click ticks
/// the range from the last line clicked. The diff's rows are given on every load, which clears the selection.
/// </summary>
public sealed class LinePicker
{
    private IReadOnlyList<DiffLineViewModel> _lines = [];
    private DiffHunkRow? _hunk;
    private DiffLineViewModel? _anchor;

    /// <summary>The hunk with ticked lines, or null.</summary>
    public DiffHunkRow? Hunk => _hunk is { Picks.HasSelection: true } ? _hunk : null;

    public void Reset(IReadOnlyList<object> rows)
    {
        Clear();
        _lines = rows.OfType<DiffLineViewModel>().Where(line => line.Mark is not null).ToArray();
    }

    /// <summary>Ticks or unticks <paramref name="line"/>, or with <paramref name="extend"/> ticks the range from the last line clicked.</summary>
    public void Toggle(DiffLineViewModel line, bool extend, string verb)
    {
        if (line.Mark is null || line.Hunk is null)
        {
            return;
        }

        if (!ReferenceEquals(_hunk, line.Hunk))
        {
            Clear();
            _hunk = line.Hunk;
        }

        if (extend && _anchor is { } anchor && ReferenceEquals(anchor.Hunk, line.Hunk))
        {
            var (from, to) = (Math.Min(anchor.Index, line.Index), Math.Max(anchor.Index, line.Index));
            foreach (var each in InHunk().Where(each => each.Index >= from && each.Index <= to))
            {
                each.Mark!.IsSelected = true;
            }
        }
        else
        {
            line.Mark.IsSelected = !line.Mark.IsSelected;
            _anchor = line;
        }

        _hunk.Picks.Set(Selected(_hunk).Count, verb);
    }

    public void Clear()
    {
        foreach (var line in InHunk())
        {
            line.Mark!.IsSelected = false;
        }

        _hunk?.Picks.Set(0, string.Empty);
        _hunk = null;
        _anchor = null;
    }

    /// <summary>The ticked lines' indices in <paramref name="hunk"/>'s lines, or null when none of its lines is ticked.</summary>
    public IReadOnlyList<int>? SelectionOf(DiffHunkRow hunk) =>
        ReferenceEquals(hunk, _hunk) && Selected(hunk) is { Count: > 0 } selected ? selected : null;

    private List<int> Selected(DiffHunkRow hunk) =>
        _lines.Where(line => ReferenceEquals(line.Hunk, hunk) && line.Mark!.IsSelected).Select(line => line.Index).ToList();

    private IEnumerable<DiffLineViewModel> InHunk() =>
        _hunk is null ? [] : _lines.Where(line => ReferenceEquals(line.Hunk, _hunk));
}
