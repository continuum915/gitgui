using GitGui.App.ViewModels;
using GitGui.Application.Diff;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

public sealed class DiffAndCommitViewModelTests
{
    private readonly Ui _ui = new();

    private ComparisonSelection Selection(string path, GitDiffSide side = GitDiffSide.WorkingTree)
    {
        var snapshot = _ui.H.Sessions.Current!;
        return new ComparisonSelection(new DiffRequest(snapshot.Session.Id, snapshot.Revision, path, side), path);
    }

    // --- diff ---

    [Fact]
    public async Task A_loaded_diff_is_split_into_classified_lines()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.DiffContent = new GitDiffContent(GitDiffKind.Text, "diff --git a/a.txt b/a.txt\n--- a/a.txt\n+++ b/a.txt\n@@ -1,2 +1,2 @@\n context\n-- removed comment\n+added\n");

        _ui.Diff.Show(Selection("a.txt"));
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);

        Assert.IsType<DiffHunkRow>(_ui.Diff.Rows[0]);
        Assert.Equal([DiffLineKind.Context, DiffLineKind.Removed, DiffLineKind.Added], _ui.Diff.Lines.Select(line => line.Kind));
        Assert.Equal(("+1", "−1", true), (_ui.Diff.AddedText, _ui.Diff.RemovedText, _ui.Diff.HasCounts));
        Assert.False(_ui.Diff.IsLoading);
    }

    [Fact]
    public async Task Split_is_one_shared_setting_that_regroups_the_rows_and_is_saved()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.DiffContent = new GitDiffContent(GitDiffKind.Text, "@@ -1 +1 @@\n-old\n+new\n");
        _ui.Diff.Show(Selection("a.txt"));
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count > 0);
        var saves = _ui.H.Git.SavedStates.Count;

        await _ui.Diff.Layout.ShowSplitCommand.ExecuteAsync(null);

        Assert.True(_ui.Diff.Layout.IsSplit);
        Assert.Equal(2, _ui.Diff.Rows.Count); // the hunk header and one paired row
        Assert.Equal(("old", "new"), (((DiffSplitRow)_ui.Diff.Rows[1]).LeftText, ((DiffSplitRow)_ui.Diff.Rows[1]).RightText));
        await Ui.UntilAsync(() => _ui.H.Git.SavedStates.Count > saves);
        Assert.Equal(DiffLayout.Split, _ui.H.Git.SavedStates[^1].Settings!.DiffLayout);

        _ui.Diff.Layout.Apply(DiffLayout.Unified); // a loaded preference is applied without saving it again
        Assert.Equal(3, _ui.Diff.Rows.Count);
        Assert.Equal(saves + 1, _ui.H.Git.SavedStates.Count);
    }

    [Fact]
    public async Task The_header_shows_the_file_and_side_and_offers_the_rows_actions()
    {
        await _ui.H.OpenAAsync(Harness.File("src/App/Program.cs", GitFileState.Modified, GitFileState.Modified));
        Assert.False(_ui.Diff.HasSelection);

        _ui.Changes.SelectedWorking = _ui.Changes.Working[0];
        var header = _ui.Diff.Header!;
        Assert.Equal(("src/App/", "Program.cs", "UNSTAGED", "M"), (header.Folder, header.Name, header.Side, header.Badge));
        Assert.Equal("Stage file", header.ToggleLabel);
        Assert.True(header.CanDiscard);
        Assert.Same(_ui.Changes.Working[0], header.Entry);
        Assert.Equal("Stage hunk", _ui.Diff.Hunks.Label);

        _ui.Changes.SelectedStaged = _ui.Changes.Staged[0];
        Assert.Equal(("STAGED", "Unstage file", false), (_ui.Diff.Header!.Side, _ui.Diff.Header.ToggleLabel, _ui.Diff.Header.CanDiscard));
        Assert.Equal("Unstage hunk", _ui.Diff.Hunks.Label);

        _ui.Changes.SelectedStaged = null;
        _ui.Diff.Show(null);
        Assert.False(_ui.Diff.HasSelection);
        Assert.Null(_ui.Diff.Header);
    }

    [Fact]
    public void A_commit_file_header_names_the_commit_and_offers_no_actions()
    {
        var file = new GitCommitFile("docs/new.md", "docs/old.md", GitFileState.Renamed);
        var header = DiffHeaderViewModel.For(new GitGui.Application.History.CommitFileRequest(null!, "3f2a91c0d1e2", file));

        Assert.Equal(("3f2a91c", "R", "docs/old.md → ", "docs/"), (header.Side, header.Badge, header.RenamedFrom, header.Folder));
        Assert.False(header.HasToggle);
        Assert.False(header.CanDiscard);
    }

    [Fact]
    public async Task A_clean_working_tree_fills_the_main_pane_with_a_message()
    {
        await _ui.H.OpenAAsync();
        Assert.Same(MainPaneMessage.WorkingTreeClean, _ui.Workspace.MainContent);

        _ui.Workspace.ShowHistoryCommand.Execute(null);
        Assert.Same(MainPaneMessage.SelectCommit, _ui.Workspace.MainContent);
    }

    [Fact]
    public async Task Rapid_selection_never_shows_a_previous_files_diff()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"), Harness.Modified("b.txt"));
        var gateA = new TaskCompletionSource();
        _ui.H.Git.DiffHook = async (target, _) =>
        {
            if (target.Path == "a.txt")
            {
                await gateA.Task;
            }

            return new GitDiffContent(GitDiffKind.Text, $"+from {target.Path}");
        };

        _ui.Diff.Show(Selection("a.txt"));
        _ui.Diff.Show(Selection("b.txt"));
        await Ui.UntilAsync(() => _ui.Diff.Lines.Count == 1);
        gateA.SetResult();
        await Task.Delay(100);

        Assert.Equal("from b.txt", Assert.Single(_ui.Diff.Lines).Text);
        Assert.Equal("b.txt", _ui.Diff.Title);
    }

    [Theory]
    [InlineData(GitDiffKind.Binary, "Binary file: contents are not shown.")]
    [InlineData(GitDiffKind.TooLarge, "This diff is too large to display.")]
    [InlineData(GitDiffKind.Empty, "No differences to show.")]
    public async Task Binary_oversized_and_empty_diffs_show_an_explicit_notice(GitDiffKind kind, string notice)
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.DiffContent = new GitDiffContent(kind, string.Empty, notice);

        _ui.Diff.Show(Selection("a.txt"));
        await Ui.UntilAsync(() => _ui.Diff.Notice is not null);

        Assert.Equal(notice, _ui.Diff.Notice);
        Assert.Empty(_ui.Diff.Lines);
    }

    [Fact]
    public async Task A_diff_failure_is_shown_as_a_notice_and_clearing_the_selection_resets_the_view()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        _ui.H.Git.DiffHook = (_, _) => throw new InvalidOperationException("no luck");

        _ui.Diff.Show(Selection("a.txt"));
        await Ui.UntilAsync(() => _ui.Diff.Notice is not null);
        Assert.Contains("no luck", _ui.Diff.Notice);

        _ui.Diff.Show(null);
        Assert.Null(_ui.Diff.Notice);
        Assert.Empty(_ui.Diff.Lines);
    }

    [Fact]
    public async Task Disposing_cancels_an_in_flight_diff_and_nothing_is_published_afterwards()
    {
        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        var gate = new TaskCompletionSource();
        _ui.H.Git.DiffHook = async (_, _) =>
        {
            await gate.Task;
            return new GitDiffContent(GitDiffKind.Text, "+late");
        };

        _ui.Diff.Show(Selection("a.txt"));
        _ui.Diff.Dispose();
        gate.SetResult();
        await Task.Delay(100);

        Assert.Empty(_ui.Diff.Lines);
    }

    // --- commit ---

    private async Task OpenStagedAsync()
    {
        await _ui.H.OpenAAsync(Harness.StagedModified("a.txt"));
    }

    [Theory]
    [InlineData(false, "", "Nothing is staged")]
    [InlineData(true, "", "Enter a commit summary")]
    [InlineData(true, "Fix bug", null)]
    public async Task The_commit_hint_explains_why_committing_is_unavailable(bool staged, string summary, string? expected)
    {
        await _ui.H.OpenAAsync(staged ? Harness.StagedModified("a.txt") : Harness.Modified("a.txt"));

        _ui.Commit.Summary = summary;

        Assert.Equal(expected is null, _ui.Commit.CommitCommand.CanExecute(null));
        if (expected is null)
        {
            Assert.Null(_ui.Commit.Hint);
        }
        else
        {
            Assert.Contains(expected, _ui.Commit.Hint);
        }
    }

    [Theory]
    [InlineData(0, false, false)]
    [InlineData(50, false, false)]
    [InlineData(51, true, false)]
    [InlineData(72, true, false)]
    [InlineData(73, false, true)]
    public void The_summary_counter_turns_amber_past_50_and_red_past_72(int length, bool amber, bool red)
    {
        _ui.Commit.Summary = new string('x', length);

        Assert.Equal($"{length}/72", _ui.Commit.SummaryCounter);
        Assert.Equal(amber, _ui.Commit.IsSummaryLong);
        Assert.Equal(red, _ui.Commit.IsSummaryTooLong);
    }

    [Fact]
    public async Task The_commit_label_says_what_would_be_committed_and_where()
    {
        Assert.Equal("Commit", _ui.Commit.CommitLabel);

        await _ui.H.OpenAAsync(Harness.Modified("a.txt"));
        Assert.Equal("Stage changes to commit", _ui.Commit.CommitLabel);
        _ui.Commit.Summary = "Fix";
        Assert.False(_ui.Commit.CommitCommand.CanExecute(null));
        Assert.Contains("Nothing is staged", _ui.Commit.CommitTooltip);

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.StagedModified("a.txt"));
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => _ui.Commit.CommitCommand.CanExecute(null));
        Assert.Equal("Commit 1 file to main", _ui.Commit.CommitLabel);
        Assert.Contains("Ctrl+Enter", _ui.Commit.CommitTooltip);

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.StagedModified("a.txt"), Harness.File("b.txt", GitFileState.Modified, GitFileState.Modified)) with
        {
            Branch = new GitRepositoryBranchStatus("(detached)", null, 0, 0)
        };
        await _ui.H.Sessions.RefreshAsync();
        await Ui.UntilAsync(() => _ui.Commit.CommitLabel != "Commit 1 file to main");
        Assert.Equal("Commit 2 files to detached HEAD", _ui.Commit.CommitLabel);
    }

    [Fact]
    public async Task After_a_commit_the_toast_names_the_commit_and_branch_and_the_first_file_is_selected()
    {
        await _ui.H.OpenAAsync(Harness.StagedModified("a.txt"), Harness.Modified("b.txt"), Harness.Modified("c.txt"));
        _ui.Changes.SelectedStaged = _ui.Changes.Staged[0];
        _ui.H.Git.CommitHook = _ =>
        {
            _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status(Harness.Modified("b.txt"), Harness.Modified("c.txt"));
            return Task.CompletedTask;
        };
        _ui.Commit.Summary = "Add a";

        await _ui.Commit.CommitCommand.ExecuteAsync(null);

        Assert.Equal("Committed abc1234 to main", _ui.State.Message);
        Assert.Equal("b.txt", _ui.Changes.SelectedWorking?.Path);
        Assert.Null(_ui.Changes.SelectedStaged);
        Assert.Equal("b.txt", _ui.Diff.Title.Split(' ')[0]);
    }

    [Fact]
    public void Committing_is_unavailable_before_a_repository_is_open()
    {
        Assert.Equal("Open a repository to commit.", _ui.Commit.Hint);
        Assert.False(_ui.Commit.CommitCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_successful_commit_clears_the_submitted_message()
    {
        await OpenStagedAsync();
        _ui.H.Git.CommitHook = _ =>
        {
            _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status();
            return Task.CompletedTask;
        };
        _ui.Commit.Summary = "Add a";
        _ui.Commit.Body = "because";

        await _ui.Commit.CommitCommand.ExecuteAsync(null);

        Assert.Equal(string.Empty, _ui.Commit.Summary);
        Assert.Equal(string.Empty, _ui.Commit.Body);
        Assert.Contains("abc1234", _ui.State.Message);
    }

    [Fact]
    public async Task Edits_typed_while_the_commit_runs_are_kept()
    {
        await OpenStagedAsync();
        _ui.H.Git.CommitHook = _ =>
        {
            _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status();
            _ui.Commit.Summary = "Add a, plus a newer thought";
            return Task.CompletedTask;
        };
        _ui.Commit.Summary = "Add a";

        await _ui.Commit.CommitCommand.ExecuteAsync(null);

        Assert.Equal("Add a, plus a newer thought", _ui.Commit.Summary);
    }

    [Fact]
    public async Task A_failed_commit_preserves_the_draft_and_explains_the_failure()
    {
        await OpenStagedAsync();
        _ui.H.Git.CommitFailure = new GitCommandException("Git did not create the commit.", new GitCommandResult(1, "", "hook said no"));
        _ui.Commit.Summary = "Add a";
        _ui.Commit.Body = "details";

        await _ui.Commit.CommitCommand.ExecuteAsync(null);

        Assert.Equal("Add a", _ui.Commit.Summary);
        Assert.Equal("details", _ui.Commit.Body);
        Assert.True(_ui.State.IsError);
        Assert.Contains("hook said no", _ui.State.Details);
    }

    [Fact]
    public async Task Drafts_are_saved_per_repository_and_restored_when_switching_back()
    {
        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status(Harness.StagedModified("b.txt")));
        await _ui.H.OpenAAsync(Harness.StagedModified("a.txt"));

        _ui.Commit.Summary = "work in progress on A";
        await Ui.UntilAsync(() => _ui.H.Git.Drafts.ContainsKey(Harness.RepoA));

        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        await Ui.UntilAsync(() => _ui.Commit.Summary == string.Empty);

        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => _ui.Commit.Summary == "work in progress on A");

        Assert.Equal("work in progress on A", _ui.H.Git.Drafts[Harness.RepoA].Summary);
    }

    [Fact]
    public async Task A_saved_draft_is_loaded_when_the_repository_opens()
    {
        _ui.H.Git.Drafts[Harness.RepoA] = new CommitDraft("Remembered", "from last session");

        await _ui.H.OpenAAsync(Harness.StagedModified("a.txt"));
        await Ui.UntilAsync(() => _ui.Commit.Summary == "Remembered");

        Assert.Equal("from last session", _ui.Commit.Body);
    }
}
