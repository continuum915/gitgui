using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.App.Commands;
using GitGui.Application.Operations;
using GitGui.Application.Preferences;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The body of "Your changes are in the way": the blocking files (at most <see cref="Shown"/>, then "and N more"), and
/// Include untracked files, shown only when there are untracked files. An untracked file in the way has to be stashed, so
/// then the box is ticked and can't be changed.
/// </summary>
public sealed partial class SwitchBlockersBody : ObservableObject
{
    public const int Shown = 8;

    [ObservableProperty]
    private bool _includeUntracked;

    public SwitchBlockersBody(IReadOnlyList<GitFileStatus> blockers, bool hasUntracked, bool includeUntracked)
    {
        Paths = blockers.Take(Shown).Select(file => file.Path).ToArray();
        More = blockers.Count > Shown ? $"and {blockers.Count - Shown} more" : null;
        HasUntracked = hasUntracked;
        UntrackedBlocks = blockers.Any(file => file.IsUntracked);
        _includeUntracked = includeUntracked || UntrackedBlocks;
    }

    public IReadOnlyList<string> Paths { get; }

    public string? More { get; }

    public bool HasMore => More is not null;

    /// <summary>The working tree has untracked files, so the choice matters.</summary>
    public bool HasUntracked { get; }

    /// <summary>An untracked file is in the way: it is stashed whatever the box says.</summary>
    public bool UntrackedBlocks { get; }

    public bool CanChooseUntracked => !UntrackedBlocks;

    public string UntrackedNote => UntrackedBlocks
        ? "An untracked file is in the way, so untracked files are stashed too."
        : "Left out, untracked files stay where they are and come along to the other branch.";
}

/// <summary>
/// What a switch does when local changes block it: asks in "Your changes are in the way" (Cancel, Stash and switch, Stash,
/// switch and re-apply), or, with Settings → General → Stash and re-apply without asking, re-applies straight away. Whether
/// untracked files go into the stash is a setting too; the dialog's box starts from it and a change there is remembered.
/// </summary>
public sealed class SwitchStashViewModel : ViewModelBase
{
    public const string KeepResult = "keep";
    public const string ReapplyResult = "reapply";

    private readonly IRepositoryPreferencesService _preferences;
    private readonly OperationStateViewModel _state;
    private readonly OverlayViewModel _overlay;
    private readonly SemaphoreSlim _saving = new(1, 1);
    private bool _withoutAsking;
    private bool _includeUntracked = true;

    public SwitchStashViewModel(IRepositoryPreferencesService preferences, OperationStateViewModel state, OverlayViewModel overlay)
    {
        _preferences = preferences;
        _state = state;
        _overlay = overlay;
        ToggleCommand = new AsyncActionCommand(_ => ChooseAsync(!_withoutAsking, _includeUntracked), state.Report);
        ToggleUntrackedCommand = new AsyncActionCommand(_ => ChooseAsync(_withoutAsking, !_includeUntracked), state.Report);
    }

    /// <summary>Settings → General: stash and re-apply without the dialog.</summary>
    public bool WithoutAsking => _withoutAsking;

    /// <summary>Settings → General: the stash takes untracked files too.</summary>
    public bool IncludeUntracked => _includeUntracked;

    public AsyncActionCommand ToggleCommand { get; }

    public AsyncActionCommand ToggleUntrackedCommand { get; }

    /// <summary>Takes the saved choices without saving them again.</summary>
    public void Apply(bool withoutAsking, bool includeUntracked)
    {
        (_withoutAsking, _includeUntracked) = (withoutAsking, includeUntracked);
        Raise(nameof(WithoutAsking));
        Raise(nameof(IncludeUntracked));
    }

    /// <summary>
    /// The answer for a switch to <paramref name="target"/>: <see cref="SwitchStashChoice.None"/> with no blockers, the
    /// dialog's choice otherwise (or re-apply without asking); null when the user cancelled. <paramref name="files"/> are
    /// all the changed files, to tell whether there are untracked ones.
    /// </summary>
    public async Task<SwitchStashChoice?> DecideAsync(IReadOnlyList<GitFileStatus> files, IReadOnlyList<GitFileStatus> blockers, string target)
    {
        if (blockers.Count == 0)
        {
            return SwitchStashChoice.None;
        }

        var body = new SwitchBlockersBody(blockers, files.Any(file => file.IsUntracked), _includeUntracked);
        if (_withoutAsking)
        {
            return new SwitchStashChoice(SwitchStash.Reapply, body.IncludeUntracked);
        }

        var mode = await _overlay.ShowAsync(Dialog(body, blockers.Count, target)) switch
        {
            ReapplyResult => SwitchStash.Reapply,
            KeepResult => SwitchStash.Keep,
            _ => (SwitchStash?)null
        };
        if (mode is null)
        {
            return null;
        }

        if (body.HasUntracked && body.CanChooseUntracked && body.IncludeUntracked != _includeUntracked)
        {
            await ChooseAsync(_withoutAsking, body.IncludeUntracked);
        }

        return new SwitchStashChoice(mode.Value, body.IncludeUntracked);
    }

    /// <summary>"Your changes are in the way", listing the blocking files.</summary>
    public static DialogViewModel Dialog(SwitchBlockersBody body, int count, string target)
    {
        var files = count == 1 ? "1 of your changed files is" : $"{count} of your changed files are";
        var dialog = new DialogViewModel("Your changes are in the way", DialogTone.Warning)
        {
            Subtitle = $"{files} also different on {target}, so Git won't switch over them.",
            Body = body,
            Command = Command(body, target),
            Width = 640
        };
        body.PropertyChanged += (_, _) => dialog.Command = Command(body, target);
        dialog.Callouts.Add(new Callout(CalloutKind.Info, "If your changes clash with the branch when they're re-applied, the stash is kept until you resolve them."));
        dialog.AddButton("Cancel", "cancel");
        dialog.AddButton("Stash and switch", KeepResult);
        dialog.AddButton("Stash, switch and re-apply", ReapplyResult, DialogButtonKind.Primary);
        return dialog;
    }

    private static string Command(SwitchBlockersBody body, string target) =>
        $"git stash push{(body.IncludeUntracked ? " -u" : string.Empty)}  ·  git switch {target}  ·  git stash pop --index";

    private async Task ChooseAsync(bool withoutAsking, bool includeUntracked)
    {
        (_withoutAsking, _includeUntracked) = (withoutAsking, includeUntracked);
        Raise(nameof(WithoutAsking));
        Raise(nameof(IncludeUntracked));
        await _saving.WaitAsync();
        try
        {
            var (asking, untracked) = (_withoutAsking, _includeUntracked);
            var saved = await _preferences.UpdateSettingsAsync(settings => settings with { StashBlockedSwitch = asking, StashUntrackedOnSwitch = untracked });
            if (saved.Warning is not null)
            {
                _state.Show(OperationOutcome.Succeeded("Save switch setting", "Switch setting changed.").WithWarnings([saved.Warning]));
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    protected override void OnDisposed() => _saving.Dispose();
}
