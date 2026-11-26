using GitGui.App.Commands;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Unsaved work in one conflicted file: the read it started from (so a write still checks against that read) and each
/// region's choice and result.
/// </summary>
public sealed record ConflictDraft(ConflictFile File, IReadOnlyList<(RegionChoice? Choice, string? Result)> Regions);

/// <summary>What the editor asks its host to do: write the file (and stage it for Mark resolved), or fill every open region.</summary>
public sealed record ConflictEditorActions(Func<ConflictEditorViewModel, bool, Task> Write, Func<ConflictEditorViewModel, ConflictSide, Task> TakeSide, Action<Exception> Report);

/// <summary>
/// The main pane for a conflicted file: loading, then either the region editor for a text
/// conflict or <see cref="Fallback"/> (today's panel) for a file the editor can't show. Context runs and region cards
/// are in <see cref="Chunks"/>; the header shows progress, the view switch, Save and Mark resolved.
/// </summary>
public sealed class ConflictEditorViewModel : ViewModelBase
{
    private readonly ConflictLayoutViewModel _layout;
    private readonly ConflictEditorActions _actions;
    private ConflictFile? _file;
    private IReadOnlyList<object> _chunks = [];
    private ConflictRegionViewModel[] _regions = [];
    private bool _dirty;
    private bool _showMine;
    private int _cursor;

    public ConflictEditorViewModel(string path, ConflictLabels labels, ConflictLayoutViewModel layout, ConflictedFileViewModel fallback, ConflictEditorActions actions)
    {
        Path = path;
        Labels = labels;
        _layout = layout;
        Fallback = fallback;
        _actions = actions;
        MarkResolvedCommand = new AsyncActionCommand(_ => _actions.Write(this, true), actions.Report, _ => CanMarkResolved);
        SaveCommand = new AsyncActionCommand(_ => _actions.Write(this, false), actions.Report, _ => IsEditor);
        UseOursForAllCommand = new AsyncActionCommand(_ => FillAll(RegionChoice.Current), actions.Report, _ => IsEditor);
        UseTheirsForAllCommand = new AsyncActionCommand(_ => FillAll(RegionChoice.Incoming), actions.Report, _ => IsEditor);
        TakeOursCommand = new AsyncActionCommand(_ => _actions.TakeSide(this, ConflictSide.Ours), actions.Report, _ => CanTakeSide);
        TakeTheirsCommand = new AsyncActionCommand(_ => _actions.TakeSide(this, ConflictSide.Theirs), actions.Report, _ => CanTakeSide);
        ShowMineCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(() =>
        {
            _showMine = !_showMine;
            RaiseAll();
        });
    }

    /// <summary>Raised when a region changes, so the host can keep the draft.</summary>
    public event EventHandler? Changed;

    /// <summary>Raised to scroll a region into view and focus it (F8 / Shift+F8).</summary>
    public event EventHandler<ConflictRegionViewModel>? FocusRequested;

    public string Path { get; }

    public ConflictLabels Labels { get; }

    public ConflictLayoutViewModel Layout => _layout;

    /// <summary>Today's panel: guidance, Mark resolved and the diff, for a file the editor can't show.</summary>
    public ConflictedFileViewModel Fallback { get; }

    public AsyncActionCommand MarkResolvedCommand { get; }

    public AsyncActionCommand SaveCommand { get; }

    public AsyncActionCommand UseOursForAllCommand { get; }

    public AsyncActionCommand UseTheirsForAllCommand { get; }

    public AsyncActionCommand TakeOursCommand { get; }

    public AsyncActionCommand TakeTheirsCommand { get; }

    /// <summary>"Show my version" in the edited-since callout: today's panel with the working file's diff, and back.</summary>
    public CommunityToolkit.Mvvm.Input.RelayCommand ShowMineCommand { get; }

    public ConflictFile? File => _file;

    public bool IsLoading => _file is null;

    public bool IsEditor => _file?.Kind == ConflictFileKind.Text;

    /// <summary>The region editor is on screen (a text conflict, not switched to "Show my version").</summary>
    public bool IsEditorShown => IsEditor && !_showMine;

    public bool IsFallback => _file is not null && (!IsEditor || _showMine);

    public bool IsShowingMine => IsEditor && _showMine;

    /// <summary>Header and fallback wording for this file and its read.</summary>
    public ConflictPanel Panel => new(Path, _file?.Kind, Labels);

    public bool CanTakeSide => Panel.CanTakeSide;

    public bool EditedSinceConflict => IsEditor && _file!.Working.EditedSinceConflict;

    public IReadOnlyList<object> Chunks => _chunks;

    public IReadOnlyList<ConflictRegionViewModel> Regions => _regions;

    public int ResolvedCount => _regions.Count(region => region.IsResolved);

    public string ProgressText => $"{ResolvedCount}/{_regions.Length} RESOLVED";

    public bool CanMarkResolved => IsEditor && _regions.All(region => region.IsResolved);

    public string MarkResolvedTip => CanMarkResolved ? "Write the merged file and stage it (git add)" : "Resolve every conflict first";

    /// <summary>Picks or edits not written to the file yet.</summary>
    public bool IsDirty => _dirty;

    /// <summary>Shows a read: the file's saved results first, then the unsaved draft (whose read it keeps, for the stale check).</summary>
    public void Load(ConflictFile file, ConflictDraft? draft)
    {
        _file = draft?.File ?? file;
        foreach (var old in _regions)
        {
            old.Dispose();
        }

        _regions = [];
        _chunks = _file is { Kind: ConflictFileKind.Text, Document: { } document } ? Build(document) : [];
        var saved = _file.Working.Saved;
        for (var i = 0; i < _regions.Length; i++)
        {
            var (choice, result) = draft is not null && draft.Regions.Count == _regions.Length ? draft.Regions[i] : (null, saved?[i]);
            _regions[i].Restore(choice, result);
        }

        _dirty = draft is not null;
        RaiseAll();
    }

    /// <summary>The draft to keep while the user looks at another file.</summary>
    public ConflictDraft? Draft() =>
        _dirty && _file is not null ? new ConflictDraft(_file, _regions.Select(region => (region.Choice, (string?)(region.IsResolved ? region.Result : null))).ToArray()) : null;

    /// <summary>The whole file with every region resolved (Mark resolved).</summary>
    public string MergedText() => ConflictMerge.Build(_file!.Document!, Results(), _file.Working.LineEnding);

    /// <summary>The file with settled regions resolved and open ones as markers (Save).</summary>
    public string PartialText() => ConflictMerge.BuildPartial(_file!.Document!, Results(), Labels.Markers, _file.Working.LineEnding);

    /// <summary>After a successful write the file on disk holds this work.</summary>
    public void MarkSaved()
    {
        _dirty = false;
        Raise(nameof(IsDirty));
    }

    /// <summary>
    /// F8 / Shift+F8: focuses the next (or previous) open region after the last one focused; from the file's edge when
    /// <paramref name="fromEdge"/> (just opened by navigation). False when there is none, so the caller moves to another file.
    /// </summary>
    public bool Navigate(bool forward, bool fromEdge = false)
    {
        var open = _regions.Where(region => region.IsOpen).ToArray();
        var target = (forward, fromEdge) switch
        {
            (true, true) => open.FirstOrDefault(),
            (false, true) => open.LastOrDefault(),
            (true, false) => open.FirstOrDefault(region => region.Index > _cursor),
            _ => open.LastOrDefault(region => region.Index < _cursor)
        };
        if (!IsEditorShown || target is null)
        {
            return false;
        }

        _cursor = target.Index;
        FocusRequested?.Invoke(this, target);
        return true;
    }

    private string?[] Results() => _regions.Select(region => region.IsResolved ? region.Result : null).ToArray();

    private IReadOnlyList<object> Build(ConflictDocument document)
    {
        var chunks = new List<object>();
        var number = 1;
        var count = document.RegionCount;
        var regions = new List<ConflictRegionViewModel>();
        for (var i = 0; i < document.Chunks.Count; i++)
        {
            switch (document.Chunks[i])
            {
                case ContextChunk context:
                    var lines = context.Lines.Select((text, k) => new ConflictLine(number + k, text)).ToArray();
                    number += lines.Length;
                    chunks.Add(new ConflictContextViewModel(lines, afterRegion: i > 0, beforeRegion: i < document.Chunks.Count - 1));
                    break;
                case ConflictRegion region:
                    number += region.Ours.Count;
                    var card = new ConflictRegionViewModel(region, count, Labels, _layout, OnRegionChanged);
                    regions.Add(card);
                    chunks.Add(card);
                    break;
            }
        }

        _regions = regions.ToArray();
        return chunks;
    }

    private Task FillAll(RegionChoice choice)
    {
        foreach (var region in _regions)
        {
            region.FillIfOpen(choice);
        }

        return Task.CompletedTask;
    }

    private void OnRegionChanged()
    {
        _dirty = true;
        RaiseAll();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RaiseAll()
    {
        Raise(string.Empty);
        foreach (var command in new[] { MarkResolvedCommand, SaveCommand, UseOursForAllCommand, UseTheirsForAllCommand, TakeOursCommand, TakeTheirsCommand })
        {
            command.RaiseCanExecuteChanged();
        }
    }

    protected override void OnDisposed()
    {
        foreach (var region in _regions)
        {
            region.Dispose();
        }
    }
}
