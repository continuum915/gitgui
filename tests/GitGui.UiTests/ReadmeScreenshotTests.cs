using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>
/// The README's screenshots, rendered from the sample repository with no notification on top. They land in
/// artifacts/ui-snapshots as readme-*.png; copy them to docs/screenshots when the UI changes visibly.
/// </summary>
public sealed class ReadmeScreenshotTests
{
    private static async Task<UiDriver> StartAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.SidebarLists.Branches.Count > 0);
        return ui;
    }

    // Dismisses the "Opened …" notification and lets its exit animation finish, so no ghost of it is captured.
    private static async Task CleanAsync(UiDriver ui)
    {
        ui.Ui.Overlay.DismissCommand.Execute(null);
        for (var i = 0; i < 40; i++)
        {
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await ui.SettleAsync();
        }
    }

    [AvaloniaFact]
    public async Task Changes_with_a_diff()
    {
        using var ui = await StartAsync();
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await ui.TypeAsync(ui.Find<TextBox>("Commit summary"), "Validate daily transfer limit per account");
        await CleanAsync(ui);
        ui.Render("readme-changes", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Split_diff_in_light()
    {
        using var ui = await StartAsync(git => git.State = git.State with { Settings = new AppSettings { DiffLayout = DiffLayout.Split } });
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await CleanAsync(ui);
        ui.Render("readme-split", ThemeVariant.Light);
    }

    [AvaloniaFact]
    public async Task History_with_graph_and_commit()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync("Show history");
        await ui.UntilAsync(() => ui.Ui.History.Commits.Count > 0);
        ui.Ui.History.SelectedCommit = ui.Ui.History.Commits[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await CleanAsync(ui);
        ui.Render("readme-history", ThemeVariant.Light);
    }

    [AvaloniaFact]
    public async Task Branch_picker()
    {
        using var ui = await StartAsync();
        await CleanAsync(ui);
        await ui.ClickAsync("Branches");
        await ui.UntilAsync(() => ui.Ui.BranchFilter.Local.Count > 0);
        ui.Render("readme-branch-picker", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Stash_detail()
    {
        using var ui = await StartAsync();
        var made = FakeStash.Make("half-done audit log export", branch: SampleRepository.Branch, id: "5e7a1b2c3d4e5f60718293a4b5c6d7e8f9a0b1c2",
            date: DateTimeOffset.Now.AddMinutes(-40), untracked: true);
        // A hex base commit, so the diff header offers File history and Blame as it does for a real stash.
        var audit = made with { ParentIds = ["3f2a91c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6", .. made.ParentIds.Skip(1)] };
        ui.Ui.H.Stash.Add(FakeStash.Make("WIP on fix/rounding", branch: "fix/rounding", date: DateTimeOffset.Now.AddDays(-2)), audit);
        ui.Git.Details[audit.Id] = new GitCommitDetails(Summary(audit.Id), "stash",
        [
            new GitCommitFile("src/Ledger/Audit/AuditLogExporter.cs", null, GitFileState.Modified) { Added = 24, Deleted = 6 },
            new GitCommitFile("src/Ledger/Audit/AuditEntry.cs", null, GitFileState.Modified) { Added = 3, Deleted = 1 },
        ]);
        ui.Git.Details[audit.UntrackedId!] = new GitCommitDetails(Summary(audit.UntrackedId!), "untracked",
            [new GitCommitFile("docs/audit-export.md", null, GitFileState.Added) { Added = 12, Deleted = 0 }]);
        ui.Ui.Stashes.Reload();
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 2);
        ui.Ui.Stashes.SelectCommand.Execute(ui.Ui.Stashes.Rows[0]);
        await ui.UntilAsync(() => ui.Ui.Diff.Title.EndsWith("stash@{0}", StringComparison.Ordinal) && ui.Ui.Diff.Lines.Count > 0);
        await CleanAsync(ui);
        ui.Render("readme-stash", ThemeVariant.Dark);
    }

    private static GitCommitSummary Summary(string id) => new(id, "stash", "Ann", DateTimeOffset.Now, []);

    [AvaloniaFact]
    public async Task Command_palette()
    {
        using var ui = await StartAsync(git => git.State = git.State with { RecentCommands = ["Fetch", "Split diff"] });
        await CleanAsync(ui);
        await ui.ClickAsync("Command palette");
        await ui.TypeAsync(ui.Find<TextBox>("Search commands"), "li");
        ui.Render("readme-palette", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Worktrees_sidebar()
    {
        using var ui = await StartAsync(git =>
        {
            git.Worktrees.Worktrees.AddRange([
                GitGui.UnitTests.Support.FakeWorktrees.Make(@"C:\src\ledger-service.spike", null),
                GitGui.UnitTests.Support.FakeWorktrees.Make(@"E:\ledger-service-usb", "release/2.4", locked: true, lockReason: "on a USB drive")]);
            git.Worktrees.Counts[@"C:\src\ledger-service.rounding"] = new GitChangeCount(2, 0);
            git.Worktrees.ArrangeDistances((SampleRepository.Branch, 3, 2), ("fix/rounding", 0, 1), ("release/2.4", 14, 0));
        });
        await ui.UntilAsync(() => ui.Ui.Worktrees.Rows.Count == 5 && ui.Ui.Worktrees.Rows.Any(row => row.HasChanges) && ui.Ui.Worktrees.Rows.Any(row => row.IsMerged));
        await CleanAsync(ui);
        ui.Render("readme-worktrees", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Hunk_and_line_staging()
    {
        using var ui = await StartAsync();
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        var ticked = ui.Ui.Diff.Lines.Where(line => line.Mark is not null).Skip(2).Take(2).ToArray();
        ui.Ui.Diff.Hunks.Toggle(ticked[0], extend: false);
        ui.Ui.Diff.Hunks.Toggle(ticked[1], extend: true);
        await CleanAsync(ui);
        ui.Render("readme-hunks", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Clone_dialog()
    {
        using var ui = await StartAsync();
        await CleanAsync(ui);
        await ui.ClickAsync("Repository");
        await ui.ClickAsync("Clone repository…");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: CloneForm });
        await ui.TypeAsync(ui.Find<TextBox>("Repository URL"), "https://github.com/acme/ledger-service.git");
        ui.Render("readme-clone", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Merge_dialog_with_a_conflict_preview()
    {
        using var ui = await StartAsync();
        await CleanAsync(ui);
        ui.Ui.H.Merge.Previews["refs/heads/main"] = FakeMerge.Make("refs/heads/main", MergePreviewKind.Conflicts, 3, "src/Ledger/Accounts/AccountService.cs");
        await ui.ClickAsync("Merge");
        await ui.TypeAsync(ui.Find<TextBox>("Branch to merge"), "main");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: MergeForm { IsLoading: false, Preview: not null } });
        await ui.SettleAsync();
        ui.Render("readme-merge", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Operation_bar_while_merging()
    {
        using var ui = await StartAsync();
        var status = SampleRepository.Status();
        ui.Git.Statuses[SampleRepository.Root] = status with
        {
            Files = [new GitFileStatus("src/Ledger/Accounts/AccountService.cs", null, GitFileState.UpdatedButUnmerged, GitFileState.UpdatedButUnmerged, true), .. status.Files.Skip(1)],
            HasConflicts = true,
            InProgressOperation = GitOperationKind.Merge,
            Operation = new GitOperationProgress(GitOperationKind.Merge) { Source = "main" }
        };
        await ui.Ui.H.Sessions.RefreshAsync();
        await ui.UntilAsync(() => ui.Ui.Changes.ConflictCount == 1);
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Conflicts[0];
        await CleanAsync(ui);
        ui.Render("readme-merging", ThemeVariant.Light);
    }

    [AvaloniaFact]
    public async Task Rebase_dialog_with_a_conflict_preview()
    {
        using var ui = await StartAsync();
        await CleanAsync(ui);
        RebaseCommit[] commits =
        [
            new("3f9a2c1d" + new string('0', 32), "Add the transfer limit policy"),
            new("8b41e07a" + new string('0', 32), "Check daily limits before a transfer"),
            new("c2d95f3e" + new string('0', 32), "Cover limits in the transfer tests")
        ];
        ui.Ui.H.Rebase.Previews["refs/heads/main"] = new RebasePreview(RebasePreviewKind.Conflicts, commits, new RebaseCommits("head", "main-tip"), "main")
        {
            StopsAt = new RebaseStop(2, commits[1], ["src/Ledger/Accounts/AccountService.cs"]),
            Upstream = $"origin/{SampleRepository.Branch}",
            Pushed = 1
        };
        await ui.ClickAsync("Rebase");
        await ui.TypeAsync(ui.Find<TextBox>("Branch to rebase onto"), "main");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RebaseForm { IsLoading: false, Preview: not null } });
        await ui.SettleAsync();
        ui.Render("readme-rebase", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Compare_with_another_worktree()
    {
        const string rounding = @"C:\src\ledger-service.rounding";
        const string fork = "b81d07e0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6";
        using var ui = await StartAsync();
        var fake = ui.Ui.H.Compare;
        var open = $"tree:{SampleRepository.Root}";
        var other = $"tree:{rounding}";
        fake.Lists[(open, other)] = FakeCompare.Files(
            new GitCommitFile("src/Ledger/Accounts/AccountService.cs", null, GitFileState.Modified) { Added = 9, Deleted = 4 },
            new GitCommitFile("src/Ledger/Accounts/TransferLimitPolicy.cs", null, GitFileState.Deleted) { Added = 0, Deleted = 16 },
            new GitCommitFile("src/Ledger/Money/Rounding.cs", null, GitFileState.Added) { Added = 31, Deleted = 0 },
            new GitCommitFile("tests/Ledger.Tests/RoundingTests.cs", null, GitFileState.Added) { Added = 24, Deleted = 0 });
        fake.Lists[(fork, open)] = FakeCompare.Files(FakeCompare.File("src/Ledger/Accounts/AccountService.cs"), FakeCompare.File("src/Ledger/Accounts/TransferLimitPolicy.cs", GitFileState.Added));
        fake.Lists[(fork, other)] = FakeCompare.Files(FakeCompare.File("src/Ledger/Accounts/AccountService.cs"), FakeCompare.File("src/Ledger/Money/Rounding.cs", GitFileState.Added));
        fake.Base = new CompareBase(fork, 3, 2);
        fake.Conflicts = new CompareConflicts(CompareConflictCheck.Done, ["src/Ledger/Accounts/AccountService.cs"]);
        fake.Uncommitted[rounding] = new CompareSide(other, "c04e1f90d1e2", 2);
        fake.DiffText = ui.Git.DiffContent.Text;
        await CleanAsync(ui);
        ui.Ui.Compare.Sides.CompareWithWorktreeCommand.Execute(rounding);
        await ui.UntilAsync(() => ui.Ui.Compare.Files.Count == 4 && ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();
        ui.Render("readme-compare", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Edit_branch_commits()
    {
        using var ui = await StartAsync();
        var rebase = ui.Ui.H.InteractiveRebase;
        EditCommitsTests.Arrange(ui.Git, rebase);
        rebase.Preview = new RebasePlanPreview(null, null) { Rewritten = 5, Pushed = 2 };
        await ui.ClickAsync("Show history");
        await CleanAsync(ui);
        await ui.ClickAsync("Edit branch commits");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RebasePlanForm { IsLoading: false, Range: not null } });
        var form = (RebasePlanForm)ui.Ui.Overlay.Dialog!.Body!;
        form.Rows.Rows[0].Action = RebaseAction.Reword;
        form.Rows.Rows[2].Action = RebaseAction.Fixup;
        form.Rows.Rows[3].Action = RebaseAction.Squash;
        form.Selection.Row = form.Rows.Rows[3];
        form.Selection.EditorText = "Add limit check to transfers\n\nIncludes the daily limit tests.";
        await ui.UntilAsync(() => form.Check.Preview is not null && form.Selection.Files.Count > 0);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        ui.Render("readme-edit-commits", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Conflict_editor()
    {
        var (ui, editor) = await ConflictEditorTests.OpenAsync();
        using var _ = ui;
        editor.Regions[0].PickCommand.Execute(RegionChoice.Current);
        await CleanAsync(ui);
        ui.Render("readme-conflict-editor", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Cherry_pick_dialog_with_an_applied_row_and_a_conflict_preview()
    {
        using var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1000);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.SidebarLists.Branches.Count > 0);
        ui.Ui.H.CommitActions.StopsAt = (_, ids) => new RebaseStop(2, new RebaseCommit(ids[0], "Show the audit trail in the report"),
            ["src/Ledger/Accounts/AccountService.cs", "src/Ledger/appsettings.Development.json"]);
        await CleanAsync(ui);
        await CherryPickDialogTests.OpenFromSidebarAsync(ui);
        await ui.ClickAsync("Select all new");
        await CherryPickDialogTests.FormAsync(ui);
        ui.Find<Avalonia.Controls.Primitives.ToggleButton>("Show conflicting files").IsChecked = true;
        await ui.SettleAsync();
        ui.Render("readme-cherry-pick", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Force_delete_dialog_listing_the_commits_only_that_branch_has()
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.LoseOnDelete("spike/audit-trail", 14);
        }, height: 1000);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.SidebarLists.Branches.Count > 0);
        await CleanAsync(ui);
        await ui.HoverAsync(ui.Find<Button>("Branch spike/audit-trail"));
        await ui.ClickAsync("Delete branch spike/audit-trail");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is BranchDeleteForm { IsLoading: false, IsForce: true });
        await ui.SettleAsync();
        ui.Render("readme-force-delete", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Fetch_progress_in_the_status_bar()
    {
        using var ui = await StartAsync();
        ui.Ui.Changes.SelectedWorking = ui.Ui.Changes.Working[0];
        await ui.UntilAsync(() => ui.Ui.Diff.Lines.Count > 0);
        await CleanAsync(ui);
        ui.Git.RemoteHook = new RemoteHold(
            new GitProgress("Counting objects", 100) { Done = 607, Total = 607, Remote = true, RemoteName = "origin" },
            new GitProgress("Compressing objects", 100) { Done = 5, Total = 5, Remote = true, RemoteName = "origin" },
            new GitProgress("Receiving objects", 42) { Done = 254, Total = 606, Transferred = "7.31 MiB", Rate = "14.47 MiB/s" }).HoldAsync;
        var fetch = ui.Ui.Remote.FetchCommand.ExecuteAsync(null);
        await ui.UntilAsync(() => ui.Ui.State.IsBusy);
        var text = ui.Find<TextBlock>("Running operation");
        await ui.UntilAsync(() => text.Text == "Fetch · Receiving objects 42% (254/606) · 7.3 MiB at 14.5 MiB/s");
        await ui.SettleAsync();
        ui.Render("readme-fetch-progress", ThemeVariant.Dark);
        ui.Ui.H.Coordinator.CancelActive();
        await fetch;
    }

    [AvaloniaFact]
    public async Task Repository_menu_with_two_groups()
    {
        using var ui = await RepositoryGroupsMenuTests.OpenMenuAsync(RepositoryGroupsMenuTests.Arrange);
        await ui.UntilAsync(() => ui.Ui.Picker.Lists.Recents.Count == 2);
        for (var i = 0; i < 40; i++)
        {
            Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await ui.SettleAsync();
        }
        ui.Render("readme-repository-groups", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task File_tab_with_blame_on()
    {
        using var ui = await BlameViewTests.StartAsync();
        await CleanAsync(ui);
        ui.Render("readme-blame", ThemeVariant.Dark);
    }

    [AvaloniaFact]
    public async Task Identity_panel_after_a_connection_check()
    {
        var work = new GitGui.Domain.Identity.SavedIdentity("work", "Test User", "test@example.com", []);
        using var ui = await StartAsync(git => git.State = git.State with { Identities = [work] });
        ui.Ui.H.Identity.Identity = ui.Ui.H.Identity.Identity with
        {
            Remotes = [.. ui.Ui.H.Identity.Identity.Remotes, FakeIdentity.Https("azure", "https://octocat@dev.azure.com/octocat/tools/_git/app", "manager", "someone@example.com")],
        };
        ui.Ui.Identity.Reload();
        await ui.Ui.Identity.WhenReadAsync();
        await CleanAsync(ui);
        await ui.ClickAsync("Repository identity: work · GitHub SSH");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog?.Body is IdentityPanelViewModel);
        ui.Ui.H.Identity.Check = new GitGui.Domain.Identity.ConnectionCheck(true, "octocat", "Authenticated as octocat");
        await ui.ClickAsync("Check connection of origin");
        await ui.UntilAsync(() => ui.FindAll<Control>("Connection of origin").Any());
        await ui.SettleAsync();
        ui.Render("readme-identity", ThemeVariant.Dark);
    }
}
