using CommunityToolkit.Mvvm.Input;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// One conflict region's card. Unsettled, it shows both sides (and the base when asked);
/// settled, its result is plain editable text that the quick picks write into. Typing marks it "edited by hand", and a
/// pick after a hand edit waits for Replace or Keep my edits, so hand-written work is never dropped silently.
/// </summary>
public sealed class ConflictRegionViewModel : ViewModelBase
{
    private readonly ConflictRegion _region;
    private readonly ConflictLayoutViewModel _layout;
    private readonly Action _changed;
    private RegionChoice? _choice;
    private RegionChoice? _pending;
    private string _result = string.Empty;
    private bool _writing;

    public ConflictRegionViewModel(ConflictRegion region, int count, ConflictLabels labels, ConflictLayoutViewModel layout, Action changed)
    {
        _region = region;
        Count = count;
        Labels = labels;
        _layout = layout;
        _changed = changed;
        PickCommand = new RelayCommand<RegionChoice>(Pick);
        EditCommand = new RelayCommand(() => Apply(RegionChoice.Current, edited: true), () => IsOpen);
        UndoCommand = new RelayCommand(Undo);
        ReplaceCommand = new RelayCommand(() => Apply(_pending ?? RegionChoice.Current, edited: false));
        KeepEditsCommand = new RelayCommand(() => SetPending(null));
        _layout.Changed += OnLayoutChanged;
    }

    public int Index => _region.Index;

    public int Count { get; }

    public ConflictLabels Labels { get; }

    public ConflictRegionNames Names => new(Index, Labels);

    public RelayCommand<RegionChoice> PickCommand { get; }

    public RelayCommand EditCommand { get; }

    public RelayCommand UndoCommand { get; }

    public RelayCommand ReplaceCommand { get; }

    public RelayCommand KeepEditsCommand { get; }

    public string OursText => _region.Ours.Count == 0 ? "(no lines)" : ConflictMerge.Text(_region.Ours);

    public string TheirsText => _region.Theirs.Count == 0 ? "(no lines)" : ConflictMerge.Text(_region.Theirs);

    public string BaseText => _region.Base.Count == 0 ? "(no lines in base: both sides added code here)" : ConflictMerge.Text(_region.Base);

    public string OursMarker => $"<<<<<<< {Labels.OursFull}";

    public string TheirsMarker => $">>>>>>> {Labels.TheirsFull}";

    public RegionChoice? Choice => _choice;

    /// <summary>The merged text for this region, bound two-way to its result box. Typing marks it edited by hand.</summary>
    public string Result
    {
        get => _result;
        set
        {
            if (_result == value)
            {
                return;
            }

            _result = value;
            if (!_writing && _choice is not null)
            {
                _choice = RegionChoice.Edited;
            }

            RaiseAll();
        }
    }

    public bool IsResolved => _choice is not null;

    public bool IsOpen => _choice is null;

    public bool IsEdited => _choice == RegionChoice.Edited;

    public bool HasPending => _pending is not null;

    public bool ShowSideBySide => IsOpen && _layout.IsSideBySide;

    public bool ShowInline => IsOpen && _layout.IsInline;

    public bool ShowBase => IsOpen && _layout.ShowBase;

    public string Title => $"Conflict {Index} of {Count}" + _choice switch
    {
        null => string.Empty,
        RegionChoice.Current => $": used {Labels.Ours}",
        RegionChoice.Incoming => $": used {Labels.Theirs}",
        RegionChoice.Both => ": kept both",
        RegionChoice.BothIncomingFirst => $": kept both, {Labels.Theirs} first",
        _ => ": edited by hand"
    };

    public string UseOursLabel => $"Use {Labels.Ours}";

    public string UseTheirsLabel => $"Use {Labels.Theirs}";

    public string BothTheirsFirstLabel => $"Both, {Labels.Theirs} first";

    /// <summary>Tooltips naming where each side came from ("Keep these lines from PULLED origin/master").</summary>
    public string UseOursTip => $"Keep these lines from {Labels.OursFull}";

    public string UseTheirsTip => $"Keep these lines from {Labels.TheirsFull}";

    public string UseBothTip => $"Keep both: {Labels.Ours} first, then {Labels.Theirs}";

    public string EditTip => $"Start from the {Labels.Ours} lines and edit the result by hand";

    /// <summary>Puts back a draft or a saved result without counting it as a new change.</summary>
    public void Restore(RegionChoice? choice, string? result)
    {
        _writing = true;
        _choice = result is null ? null : choice ?? Guess(result);
        _result = result ?? string.Empty;
        _writing = false;
        RaiseAll(notify: false);
    }

    /// <summary>Fills an open region (the "… for all" choices); a region already settled keeps its result.</summary>
    public void FillIfOpen(RegionChoice choice)
    {
        if (IsOpen)
        {
            Apply(choice, edited: false);
        }
    }

    private void Pick(RegionChoice choice)
    {
        if (_choice == RegionChoice.Edited)
        {
            SetPending(choice); // never silently drop a hand edit
            return;
        }

        Apply(choice, edited: false);
    }

    private void Apply(RegionChoice choice, bool edited)
    {
        _pending = null;
        _writing = true;
        _choice = edited ? RegionChoice.Edited : choice;
        _result = ConflictMerge.Text(_region.Lines(choice));
        _writing = false;
        RaiseAll();
    }

    private void Undo()
    {
        _pending = null;
        _choice = null;
        _result = string.Empty;
        RaiseAll();
    }

    private void SetPending(RegionChoice? choice)
    {
        _pending = choice;
        Raise(nameof(HasPending));
    }

    // A saved result is shown as the pick it equals, else as a hand edit.
    private RegionChoice Guess(string result) =>
        new[] { RegionChoice.Current, RegionChoice.Incoming, RegionChoice.Both, RegionChoice.BothIncomingFirst }
            .Cast<RegionChoice?>().FirstOrDefault(choice => ConflictMerge.Text(_region.Lines(choice!.Value)) == result) ?? RegionChoice.Edited;

    private void RaiseAll(bool notify = true)
    {
        Raise(string.Empty);
        EditCommand.NotifyCanExecuteChanged();
        if (notify)
        {
            _changed();
        }
    }

    private void OnLayoutChanged(object? sender, EventArgs e) => Raise(string.Empty);

    protected override void OnDisposed() => _layout.Changed -= OnLayoutChanged;
}
