using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The plan editor from History's "Edit branch commits…", and an edit stop in the bar.</summary>
public sealed class EditCommitsTests
{
    private const string Start = "b81d07e0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static readonly (string Id, string Subject, string File, bool Pushed)[] Plan =
    [
        ("91ac4d20d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", "Introduce TransferLimitPolicy options", "src/Ledger/Accounts/TransferLimitOptions.cs", true),
        ("4c8e2b10d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", "Add limit check to transfers", "src/Ledger/Accounts/AccountService.cs", true),
        ("e5d1a7f0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", "Fix typo in limit message", "src/Ledger/Accounts/AccountService.cs", false),
        ("7a90c3e0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", "WIP tests for daily limit", "tests/Ledger.Tests/TransferTests.cs", false),
        ("3f2a91c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", "Validate daily transfer limit per account", "src/Ledger/Accounts/TransferLimitPolicy.cs", false),
    ];

    internal static void Arrange(FakeGit git, FakeInteractiveRebase rebase)
    {
        var now = DateTimeOffset.Now;
        var commits = Plan.Select((commit, i) => new RebaseRangeCommit(commit.Id, commit.Subject, commit.Subject, i < 2 ? "Mara Okafor" : "Jonas Weber", now.AddHours(-30 + i * 6)) { Pushed = commit.Pushed }).ToList();
        var starts = commits.Take(commits.Count - 1).Reverse().Append(new RebaseRangeCommit(Start, "Bump Npgsql to 8.0.4", "Bump Npgsql to 8.0.4", "renovate[bot]", now.AddDays(-2))).ToList();
        rebase.Default = new RebaseRange(Plan[^1].Id, Start, commits, starts)
        {
            DefaultReason = "Since it forked from origin/main",
            Limit = RebaseRangeLimit.Merge,
            LimitId = "5e7720b0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6",
            Upstream = "origin/" + SampleRepository.Branch
        };
        foreach (var (id, subject, file, _) in Plan)
        {
            git.Details[id] = new GitCommitDetails(new GitCommitSummary(id, subject, "Mara Okafor", now, [Start]), string.Empty,
                [new GitCommitFile(file, null, GitFileState.Modified) { Added = 7, Deleted = 2 }]);
        }
    }

    private static async Task<(UiDriver Ui, RebasePlanForm Form)> OpenAsync(Action<FakeInteractiveRebase>? arrange = null)
    {
        UiDriver? ui = null;
        ui = await UiDriver.StartAsync(git => SampleRepository.Arrange(git), height: 1000);
        Arrange(ui.Git, ui.Ui.H.InteractiveRebase);
        arrange?.Invoke(ui.Ui.H.InteractiveRebase);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        await ui.ClickAsync("Show history");
        await ui.ClickAsync("Edit branch commits");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RebasePlanForm { IsLoading: false, Range: not null } });
        await ui.SettleAsync();
        return (ui, (RebasePlanForm)ui.Ui.Overlay.Dialog!.Body!);
    }

    private static RebasePlanRowViewModel Row(RebasePlanForm form, int index) => form.Rows.Rows[index];

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task History_opens_the_plan_editor_and_a_plan_with_pushed_commits_warns(string theme)
    {
        var (ui, form) = await OpenAsync(rebase => rebase.Preview = new RebasePlanPreview(null, null) { Rewritten = 4, Pushed = 1 });
        using var _ = ui;

        Row(form, 2).Action = RebaseAction.Fixup;
        Row(form, 3).Action = RebaseAction.Squash;
        form.Selection.Row = Row(form, 3);
        form.Selection.EditorText = "Add limit check to transfers\n\nIncludes the daily limit tests.";
        Row(form, 0).Action = RebaseAction.Reword;
        await ui.UntilAsync(() => form.Check.Preview is not null);
        await ui.SettleAsync();

        Assert.Equal($"Edit commits on {SampleRepository.Branch} · 5 commits after b81d07e", ui.Find<TextBlock>("Dialog title").Text);
        Assert.Equal("5 commits → 3 · 1 reworded · 2 squashed", ui.Find<TextBlock>("Plan summary").Text);
        Assert.True(ui.Find<ContentControl>("Pushed commits warning").IsEffectivelyVisible);
        Assert.Equal("Older commits are behind a merge (5e7720b)", ui.Find<TextBlock>("Range limit").Text);
        Assert.True(ui.FindAll<Button>("Apply").Single().IsEffectivelyEnabled);
        Assert.Equal(DialogTone.Warning, ui.Ui.Overlay.Dialog!.Tone);
        ui.Render("edit-commits", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_plan_that_would_conflict_says_where_it_stops(string theme)
    {
        var stop = new RebaseStop(2, new RebaseCommit(Plan[2].Id, Plan[2].Subject), [Plan[2].File]);
        var (ui, form) = await OpenAsync(rebase => rebase.Preview = new RebasePlanPreview(stop, null) { Rewritten = 3 });
        using var _ = ui;

        form.Selection.Row = Row(form, 2);
        form.MoveUpCommand.Execute(null);
        await ui.UntilAsync(() => form.Check.Preview is not null);
        ui.Find<ToggleButton>("Show conflicting files").IsChecked = true;
        await ui.SettleAsync();

        Assert.Equal("Stops at step 2 of 5 (Fix typo in limit message) with conflicts in 1 file", ui.Find<TextBlock>("Plan conflict line").Text);
        ui.Render("edit-commits-conflict", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task The_plan_list_takes_keys_and_apply_runs_the_plan()
    {
        var (ui, form) = await OpenAsync();
        using var _ = ui;

        await ui.UntilAsync(() => ui.Find<ListBox>("Plan").IsKeyboardFocusWithin);
        await ui.PressAsync(Key.Up);
        await ui.PressAsync(Key.D);
        await ui.PressAsync(Key.Up);
        await ui.PressAsync(Key.Up, RawInputModifiers.Alt);
        await ui.PressAsync(Key.Up, RawInputModifiers.Alt);
        await ui.PressAsync(Key.Down, RawInputModifiers.Alt);
        await ui.UntilAsync(() => !form.Check.IsLoading);

        Assert.Equal(RebaseAction.Drop, form.Rows.Rows.Single(row => row.Subject == Plan[3].Subject).Action);
        Assert.Equal(Plan[2].Subject, Row(form, 1).Subject);
        Assert.Same(Row(form, 1), form.Selection.Row);
        await ui.ClickAsync(ui.FindAll<Button>("Apply").Single());
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is not null);

        Assert.Equal($"Rewrote {SampleRepository.Branch} · 5 commits → 4", ui.Ui.Overlay.Toast!.Message);
        var plan = ui.Ui.H.InteractiveRebase.RunCalls.Single().Plan;
        Assert.Equal([Plan[0].Id, Plan[2].Id, Plan[1].Id, Plan[3].Id, Plan[4].Id], plan.Steps.Select(step => step.CommitId));
    }

    [AvaloniaFact]
    public async Task Changing_a_rows_action_selects_it_so_its_message_can_be_typed()
    {
        var (ui, form) = await OpenAsync();
        using var _ = ui;
        await ui.ClickAsync(ui.Find<Control>($"Plan row {Plan[2].Subject}"));
        Row(form, 2).Action = RebaseAction.Fixup; // through its picker

        Row(form, 3).Action = RebaseAction.Reword; // another row's picker, without clicking that row first
        await ui.SettleAsync();
        var message = ui.Find<TextBox>("Commit message");
        Assert.False(message.IsReadOnly);
        message.SelectAll();
        await ui.TypeAsync(message, "Add limit tests");

        Assert.Equal("Add limit tests", form.Plan!.Steps[3].Message);
    }

    [AvaloniaFact]
    public async Task Keyboard_only_a_history_commit_is_reworded_from_its_context_menu()
    {
        using var ui = await UiDriver.StartAsync(git => SampleRepository.Arrange(git), height: 1000);
        string Padded(string id) => id.PadRight(40, '0');
        var now = DateTimeOffset.Now;
        var older = new RebaseRangeCommit(Padded("91ac4d2"), "Introduce TransferLimitPolicy options", "Introduce TransferLimitPolicy options", "Mara Okafor", now.AddDays(-1));
        var head = new RebaseRangeCommit(Padded("3f2a91c"), "Validate daily transfer limit per account", "Validate daily transfer limit per account", "Mara Okafor", now);
        var merge = new RebaseRangeCommit(Padded("5e7720b"), "Merge pull request #212 from fix/rounding", "Merge", "Jonas Weber", now.AddDays(-2));
        ui.Ui.H.InteractiveRebase.Default = new RebaseRange(SampleRepository.Status().Branch.HeadId!, merge.Id, [older, head], [older, merge]) { Limit = RebaseRangeLimit.Merge, LimitId = merge.Id };
        ui.Git.Details[older.Id] = new GitCommitDetails(new GitCommitSummary(older.Id, older.Subject, "Mara Okafor", now, [merge.Id]), string.Empty,
            [new GitCommitFile("src/Ledger/Accounts/TransferLimitOptions.cs", null, GitFileState.Added) { Added = 14, Deleted = 0 }]);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        await ui.PressAsync(Key.D2, RawInputModifiers.Control);
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);

        ui.Find<ListBox>("Commits").ContainerFromIndex(0)!.Focus(); // as Tab would land there
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(ui.Find<ListBox>("Commits").ContextMenu!.IsOpen);
        await ui.PressAsync(Key.Down); // Create branch here…
        await ui.PressAsync(Key.Down); // Create tag…
        await ui.PressAsync(Key.Down); // Revert…, past the separator
        await ui.PressAsync(Key.Down); // Reset … to here…
        await ui.PressAsync(Key.Down); // Reword…, past the separator
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RebasePlanForm { IsLoading: false, Range: not null } });
        var form = (RebasePlanForm)ui.Ui.Overlay.Dialog!.Body!;
        var message = ui.Find<TextBox>("Commit message");
        await ui.UntilAsync(() => message.IsFocused);
        message.SelectAll();
        await ui.TypeAsync(message, "Add TransferLimitPolicy options");
        Assert.True(form.CanSubmit);
        await ui.ClickAsync(ui.FindAll<Button>("Apply").Single());
        await ui.UntilAsync(() => ui.Ui.H.InteractiveRebase.RunCalls.Count == 1);

        var plan = ui.Ui.H.InteractiveRebase.RunCalls.Single().Plan;
        Assert.Equal(RebaseAction.Reword, plan.Steps[0].Action);
        Assert.Equal("Add TransferLimitPolicy options", plan.Steps[0].Message);
        Assert.Equal(older.Id, form.Rows.Rows[0].Commit.Id);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task An_edit_stop_shows_in_the_bar_and_the_composer(string theme)
    {
        var status = SampleRepository.Status();
        var stopped = status with
        {
            Files = [new GitFileStatus("src/Ledger/Accounts/AccountService.cs", null, GitFileState.Modified, GitFileState.Unmodified, false)],
            InProgressOperation = GitOperationKind.Rebase,
            Operation = new GitOperationProgress(GitOperationKind.Rebase)
            {
                Branch = SampleRepository.Branch, Onto = "main", Step = 2, Total = 5,
                CurrentCommitId = Plan[1].Id, CurrentSubject = Plan[1].Subject, CurrentAction = RebaseAction.Edit, StoppedToEdit = true
            }
        };
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Statuses[SampleRepository.Root] = stopped;
        });
        await ui.UntilAsync(() => ui.Ui.Operation.Steps.IsVisible);
        await ui.SettleAsync();

        Assert.Equal("step 2 of 5 · stopped to edit 4c8e2b1", ui.Ui.Operation.Detail);
        Assert.Equal("Change files and stage them, then Continue to add them to this commit.", ui.Ui.Operation.Hint);
        Assert.Equal("Stage your changes, then Continue from the bar above to add them to this commit.", ui.Ui.Commit.Hint);
        ui.Render("edit-stop-bar", Theme(theme));
        BindingErrors.AssertNone();
    }
}
