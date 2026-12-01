using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The conflict editor in the real window, with snapshots in Dark and Light.</summary>
public sealed class ConflictEditorTests
{
    private const string First = "src/Ledger/Accounts/AccountService.cs";
    private const string Second = "tests/Ledger.Tests/TransferTests.cs";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static GitFileStatus Conflicted(string path) =>
        new(path, null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true);

    private static GitRepositoryStatus Merging(params GitFileStatus[] conflicts)
    {
        var status = SampleRepository.Status();
        return status with
        {
            Files = [.. conflicts, .. status.Files.Skip(2)],
            HasConflicts = conflicts.Any(file => file.IsUnmerged),
            InProgressOperation = GitOperationKind.Merge,
            Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "fix/rounding" }
        };
    }

    /// <summary>Two regions in a C# method, as in the design's screenshot.</summary>
    private static string Source()
    {
        string Open = new string('<', 32) + " CURRENT", Base = new string('|', 32) + " BASE", Sep = new('=', 32), Close = new string('>', 32) + " INCOMING";
        return string.Join('\n',
            "public async Task TransferAsync(TransferRequest request, CancellationToken ct)",
            "{",
            "    var source = await _accounts.GetAsync(request.SourceId, ct);",
            "    var target = await _accounts.GetAsync(request.TargetId, ct)",
            "        ?? throw new AccountNotFoundException(request.TargetId);",
            Open, "    var limit = await _limits.EvaluateAsync(source, amount, ct);", "    if (!limit.Allowed)", "        return Result.Fail<Transfer>(limit.Reason);",
            Base, "    var amount = request.Amount;",
            Sep, "    var amount = Rounding.Round(request.Amount);", Close,
            "",
            "    using var tx = await _db.BeginTransactionAsync(ct);",
            Open, "    source.Debit(request.Amount, limit.Reference);", "    target.Credit(request.Amount, limit.Reference);",
            Base, "    source.Debit(request.Amount);", "    target.Credit(request.Amount);",
            Sep, "    source.Debit(amount);", "    target.Credit(amount);", Close,
            "    await _db.SaveChangesAsync(ct);",
            "    await tx.CommitAsync(ct);",
            "}") + "\n";
    }

    internal static async Task<(UiDriver Ui, ConflictEditorViewModel Editor)> OpenAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        ui.Ui.H.ConflictFiles.Files[First] = FakeConflicts.Text(First, Source());
        ui.Ui.H.ConflictFiles.Files[Second] = FakeConflicts.Text(Second, FakeConflicts.TwoRegions());
        ui.Git.Statuses[SampleRepository.Root] = Merging(Conflicted(First), Conflicted(Second));
        await ui.Ui.H.Sessions.RefreshAsync();
        await ui.UntilAsync(() => ui.Ui.Changes.ConflictCount == 2);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Conflicts.Single(entry => entry.Path == First);
        var editor = (ConflictEditorViewModel)ui.Ui.Workspace.MainContent;
        await ui.UntilAsync(() => editor.IsEditor);
        await ui.SettleAsync();
        return (ui, editor);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Regions_are_picked_and_edited_and_a_pick_after_an_edit_asks(string theme)
    {
        var (ui, editor) = await OpenAsync();
        using var _ = ui;
        Assert.False(ui.Find<Button>("Mark resolved").IsEffectivelyEnabled);
        ui.Render("conflict-editor-open", Theme(theme));

        await ui.ClickAsync("Use your branch in conflict 1");
        await ui.ClickAsync("Edit conflict 2");
        await ui.SettleAsync();
        editor.Regions[1].Result = "    source.Debit(amount, limit.Reference);\n    target.Credit(amount, limit.Reference);";
        await ui.ClickAsync("Use merged branch in conflict 2");
        await ui.SettleAsync();

        Assert.True(editor.Regions[1].HasPending);
        Assert.Equal("2/2 RESOLVED", editor.ProgressText);
        Assert.True(ui.Find<Button>("Mark resolved").IsEffectivelyEnabled);
        ui.Render("conflict-editor-picked", Theme(theme));

        await ui.ClickAsync("Keep what I typed in conflict 2");
        await ui.SettleAsync();
        Assert.Contains("limit.Reference", editor.Regions[1].Result);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Inline_markers_with_the_base(string theme)
    {
        var (ui, editor) = await OpenAsync();
        using var _ = ui;

        await ui.ClickAsync("Inline markers");
        await ui.ClickAsync("Show base");
        await ui.SettleAsync();

        Assert.All(editor.Regions, region => Assert.True(region.ShowInline && region.ShowBase));
        ui.Render("conflict-editor-inline-base", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Mark_resolved_writes_stages_and_opens_the_next_conflict()
    {
        var (ui, _) = await OpenAsync();
        using var __ = ui;
        ui.Ui.H.ConflictFiles.Written = _ => ui.Git.Statuses[SampleRepository.Root] =
            Merging(new GitFileStatus(First, null, GitFileState.Modified, GitFileState.Unmodified, false), Conflicted(Second));

        await ui.ClickAsync("Use merged branch in conflict 1");
        await ui.ClickAsync("Use your branch in conflict 2");
        await ui.ClickAsync("Mark resolved");
        await ui.UntilAsync(() => ui.Ui.Changes.SelectedWorking?.Path == Second);
        await ui.SettleAsync();

        Assert.Contains("Rounding.Round", Assert.Single(ui.Ui.H.ConflictFiles.Writes).Text);
        Assert.StartsWith($"Resolved '{First}'", ui.Ui.Overlay.Toast!.Message);
        var next = Assert.IsType<ConflictEditorViewModel>(ui.Ui.Workspace.MainContent);
        await ui.UntilAsync(() => next.IsEditor && next.Path == Second);
    }

    [AvaloniaFact]
    public async Task Save_keeps_open_regions_as_markers()
    {
        var (ui, editor) = await OpenAsync();
        using var _ = ui;

        await ui.ClickAsync("Use both in conflict 1");
        editor.SaveCommand.Execute(null);
        await ui.UntilAsync(() => ui.Ui.H.ConflictFiles.Writes.Count == 1);

        var text = ui.Ui.H.ConflictFiles.Writes[0].Text;
        Assert.Contains("<<<<<<< YOUR BRANCH ", text);
        Assert.Contains(">>>>>>> MERGING IN fix/rounding", text);
        Assert.DoesNotContain(ui.Git.IndexCalls, call => call.Operation == "stage");
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_file_changed_on_disk_asks_before_writing(string theme)
    {
        var (ui, editor) = await OpenAsync();
        using var _ = ui;
        ui.Ui.H.ConflictFiles.ChangedOnDisk.Add(First);
        await ui.ClickAsync("Use your branch in conflict 1");
        await ui.ClickAsync("Use your branch in conflict 2");

        await ui.ClickAsync("Mark resolved");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();
        ui.Render("conflict-editor-stale", Theme(theme));

        Assert.Empty(ui.Ui.H.ConflictFiles.Writes);
        await ui.ClickAsync("Cancel");
        Assert.True(editor.IsDirty);
    }
}
