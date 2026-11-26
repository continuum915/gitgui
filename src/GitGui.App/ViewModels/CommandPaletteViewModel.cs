using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using GitGui.App.Commands;
using GitGui.App.Palette;

namespace GitGui.App.ViewModels;

/// <summary>
/// The command palette (Ctrl+K): one filter over every source's items, one section per source in the order they were
/// added, ranked within each section. ↑/↓ move over the rows that can run; running a row closes the palette first
/// (so a dialog it opens is not hidden behind it) and then runs the item's own command.
/// </summary>
public sealed partial class CommandPaletteViewModel : ObservableObject
{
    private readonly List<PaletteSource> _sources = new();
    private readonly Action<Exception> _report;
    private readonly PaletteRecentsViewModel _recents;
    private string _filter = string.Empty;
    private IReadOnlyList<PaletteRow> _rows = [];

    [ObservableProperty]
    private bool _isOpen;

    [ObservableProperty]
    private IReadOnlyList<object> _entries = [];

    /// <param name="recents">Records the commands run from the palette.</param>
    /// <param name="report">Reports a source that failed to load (the palette still shows the others).</param>
    public CommandPaletteViewModel(PaletteRecentsViewModel recents, Action<Exception>? report = null)
    {
        _recents = recents;
        _report = report ?? (_ => { });
        OpenCommand = new RelayCommand(() => IsOpen = true);
        RunCommand = new RelayCommand<PaletteRow>(Run);
        RunHighlightedCommand = new RelayCommand(() => Run(_rows.FirstOrDefault(row => row.IsHighlighted)));
    }

    /// <summary>Recently used commands, shown first while the filter is empty.</summary>
    public PaletteRecentsViewModel Recents => _recents;

    public IRelayCommand OpenCommand { get; }

    public IRelayCommand<PaletteRow> RunCommand { get; }

    public IRelayCommand RunHighlightedCommand { get; }

    public string Filter
    {
        get => _filter;
        set
        {
            if (SetProperty(ref _filter, value ?? string.Empty))
            {
                Rebuild();
            }
        }
    }

    public IReadOnlyList<PaletteRow> Rows => _rows;

    public bool HasNoMatches => _rows.Count == 0;

    public string NoMatchesText => $"No commands, branches or files match '{_filter.Trim()}'";

    /// <summary>Adds a section after the existing ones.</summary>
    public void AddSource(PaletteSource source) => _sources.Add(source);

    /// <summary>Moves the highlight by <paramref name="delta"/> runnable rows, stopping at the ends.</summary>
    public void Move(int delta)
    {
        var runnable = _rows.Where(row => row.IsEnabled).ToList();
        if (runnable.Count == 0)
        {
            return;
        }

        var current = runnable.FindIndex(row => row.IsHighlighted);
        Highlight(runnable[Math.Clamp(current + delta, 0, runnable.Count - 1)]);
    }

    partial void OnIsOpenChanged(bool value)
    {
        if (!value)
        {
            return;
        }

        _filter = string.Empty;
        OnPropertyChanged(nameof(Filter));
        Rebuild();
        foreach (var load in _sources.Select(source => source.Load).OfType<Func<Task>>())
        {
            LoadThenRebuild(load);
        }
    }

    private void LoadThenRebuild(Func<Task> load) =>
        Background.Run(async () =>
        {
            await load();
            if (IsOpen)
            {
                Rebuild();
            }
        }, _report);

    private void Rebuild()
    {
        var entries = new List<object>();
        var rows = new List<PaletteRow>();
        var limitless = _filter.Trim().Length > 0;
        foreach (var source in _sources.Where(source => !limitless || !source.OnlyWhenEmpty))
        {
            var ranked = PaletteMatcher.Rank(source.Items(), item => item.MatchAgainst(_filter));
            var shown = ranked.Take((limitless ? source.FilteredLimit : source.EmptyFilterLimit) ?? int.MaxValue).ToList();
            if (shown.Count == 0)
            {
                continue;
            }

            entries.Add(new PaletteHeader(shown[0].Item.Section));
            foreach (var (item, match) in shown)
            {
                var row = new PaletteRow(item, match);
                rows.Add(row);
                entries.Add(row);
            }
        }

        _rows = rows;
        Entries = entries;
        Highlight(rows.FirstOrDefault(row => row.IsEnabled));
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(HasNoMatches));
        OnPropertyChanged(nameof(NoMatchesText));
    }

    private void Highlight(PaletteRow? target)
    {
        foreach (var row in _rows)
        {
            row.IsHighlighted = ReferenceEquals(row, target);
        }
    }

    private void Run(PaletteRow? row)
    {
        if (row is not { IsEnabled: true } || !row.Item.Command.CanExecute(row.Item.Parameter))
        {
            return;
        }

        IsOpen = false;
        if (row.Item.RecentKey is { } key)
        {
            _recents.Record(key);
        }

        row.Item.Command.Execute(row.Item.Parameter);
    }
}
