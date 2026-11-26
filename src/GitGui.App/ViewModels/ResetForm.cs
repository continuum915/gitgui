using CommunityToolkit.Mvvm.ComponentModel;
using GitGui.Application.Merge;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// What the reset dialog knows when it opens: the branch ("main"; null when HEAD is detached) and how the target is named
/// ("a1b2c3d" with its subject for a History row, "origin/main" for the upstream).
/// </summary>
public sealed record ResetContext(string? Branch, string TargetName, string? TargetSubject);

/// <summary>
/// Body of the reset dialog: the commits leaving the branch (or how far it moves forward),
/// the three modes with mixed preselected, and for hard the danger form with what is lost and the backup tick.
/// </summary>
public sealed partial class ResetForm : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSoft), nameof(IsMixed), nameof(IsHard), nameof(LossCallout), nameof(CanBackUp), nameof(ForwardNote), nameof(Request), nameof(Command), nameof(ActionLabel))]
    private ResetMode _mode = ResetMode.Mixed;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Request), nameof(Command))]
    private bool _backUp = true;

    public ResetForm(ResetContext context, ResetPreview preview)
    {
        Context = context;
        Preview = preview;
    }

    public ResetContext Context { get; }

    public ResetPreview Preview { get; }

    private string Branch => Context.Branch ?? "HEAD";

    private string TargetShort => Preview.TargetId.Length > 7 ? Preview.TargetId[..7] : Preview.TargetId;

    public string Title => Context.Branch is null
        ? $"Move detached HEAD to {Context.TargetName}"
        : $"Reset {Context.Branch} to {Context.TargetName}" + (Context.TargetSubject is { } subject ? $" {subject}" : string.Empty);

    public bool IsSoft { get => Mode == ResetMode.Soft; set => Pick(value, ResetMode.Soft); }

    public bool IsMixed { get => Mode == ResetMode.Mixed; set => Pick(value, ResetMode.Mixed); }

    public bool IsHard { get => Mode == ResetMode.Hard; set => Pick(value, ResetMode.Hard); }

    public IReadOnlyList<RebaseCommit> Leaving => Preview.Leaving;

    public bool HasLeaving => Preview.LeavingCount > 0;

    /// <summary>"3 commits leave main", or null when none do.</summary>
    public string? LeavingTitle => Preview.LeavingCount switch
    {
        0 => null,
        1 => $"1 commit leaves {Branch}",
        var count => $"{count} commits leave {Branch}"
    };

    public string? MoreLeaving => Preview.LeavingCount > Preview.Leaving.Count ? $"and {Preview.LeavingCount - Preview.Leaving.Count} more" : null;

    /// <summary>"main moves forward 2 commits", when the target has commits HEAD lacks.</summary>
    public string? ForwardLine => Preview.Forward > 0 ? $"{Branch} moves forward {MergeMessages.Count(Preview.Forward, "commit")}" : null;

    /// <summary>A soft or mixed reset forward leaves the files as they are, so the incoming commits show as changes to undo.</summary>
    public string? ForwardNote => Preview.Forward > 0 && !IsHard
        ? "Your files stay as they are, so the incoming commits' changes show as changes that would undo them. Choose Discard everything to make the files match."
        : null;

    public string? UniqueLine => Preview.Unique switch
    {
        0 => null,
        1 => "1 of these is on no other branch. Afterwards only the reflog has it (git reflog).",
        var count => $"{count} of these are on no other branch. Afterwards only the reflog has them (git reflog)."
    };

    public Callout? PushedCallout => Preview.Pushed > 0 && Preview.Upstream is { } upstream
        ? new Callout(CalloutKind.Warn, (Preview.Pushed == 1 ? "1 of these commits is" : $"{Preview.Pushed} of these commits are")
            + $" already on {upstream}. {upstream} keeps them; Pull would bring them back. To remove them there too you will need to force push. To undo a pushed commit without rewriting, use Revert instead.")
        : null;

    public string SoftDetail => "The leaving commits' changes and your staged work stay staged.";

    public string MixedDetail => "Everything stays in your files, nothing staged.";

    public string HardDetail => $"Files match {TargetShort}. Uncommitted changes to tracked files are lost.";

    /// <summary>The danger callout of the hard form: what is lost.</summary>
    public Callout? LossCallout => IsHard ? new Callout(CalloutKind.Danger, LossText()) : null;

    public IReadOnlyList<string> LostPaths => MergePreviewText.Capped(Preview.LostPaths);

    public string? OverwrittenLine => Preview.OverwrittenUntracked.Count switch
    {
        0 => null,
        1 => $"1 untracked file will be replaced by {TargetShort}'s version",
        var count => $"{count} untracked files will be replaced by {TargetShort}'s version"
    };

    public IReadOnlyList<string> OverwrittenPaths => MergePreviewText.Capped(Preview.OverwrittenUntracked);

    /// <summary>The backup tick shows for a hard reset that would lose uncommitted changes.</summary>
    public bool CanBackUp => IsHard && Preview.LostPaths.Count > 0;

    public string ActionLabel => IsHard ? "Reset and discard" : "Reset";

    public ResetRequest Request => new(Preview.TargetId, Mode, CanBackUp && BackUp);

    /// <summary><c>git reset --soft|--mixed|--hard a1b2c3d</c>, after the backup's <c>git stash store</c> line when ticked.</summary>
    public string Command
    {
        get
        {
            var reset = "git " + string.Join(' ', CommitActionCommand.Reset(Request).Select(argument => argument == Preview.TargetId ? TargetShort : argument));
            return Request.BackUp
                ? $"git stash store -m \"{CommitActionCommand.ResetBackupMessage(Preview.TargetId)}\" $(git stash create)\n{reset}"
                : reset;
        }
    }

    private string LossText()
    {
        var lost = Preview.LostPaths.Count;
        var files = MergeMessages.Count(lost, "file");
        return (HasLeaving, lost > 0) switch
        {
            (true, true) => $"This discards the leaving commits' changes and your uncommitted changes in {files}.",
            (false, true) => $"This discards your uncommitted changes in {files}.",
            (true, false) => "This discards the leaving commits' changes. You have no uncommitted changes to lose.",
            _ => $"Your files will match {TargetShort}. You have no uncommitted changes to lose."
        };
    }

    private void Pick(bool chosen, ResetMode mode)
    {
        if (chosen)
        {
            Mode = mode;
        }
    }
}
