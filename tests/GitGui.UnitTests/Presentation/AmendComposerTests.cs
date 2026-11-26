using GitGui.App.ViewModels;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The composer's Amend checkbox.</summary>
public sealed class AmendComposerTests
{
    private const string Head = "a1b2c3d4e5f60718293a4b5c6d7e8f9a0b1c2d3e";

    private readonly Ui _ui = new();

    private AmendViewModel Amend => _ui.Commit.Amend;

    private static GitRepositoryStatus Status(string? head = Head, bool unborn = false, params GitFileStatus[] files) =>
        Harness.Status(files) with { Branch = new GitRepositoryBranchStatus("main", "origin/main", 0, 0, unborn) { HeadId = head } };

    private async Task StartAsync(GitRepositoryStatus? status = null)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, status ?? Status());
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
        await Ui.UntilAsync(() => _ui.Commit.Hint is not null);
    }

    private async Task TickAsync()
    {
        Amend.IsAmending = true;
        await Ui.UntilAsync(() => Amend.IsAmending);
    }

    private async Task SetHeadAsync(string head, params GitFileStatus[] files)
    {
        _ui.H.Git.Statuses[Harness.RepoA] = Status(head, files: files);
        await _ui.H.Sessions.RefreshAsync();
    }

    [Fact]
    public async Task Ticking_shows_the_last_commits_message_and_unticking_brings_the_draft_back()
    {
        await StartAsync();
        _ui.Commit.Summary = "My draft";
        _ui.Commit.Body = "draft body";

        await TickAsync();

        Assert.Equal(("Fix rounding", "Body text"), (_ui.Commit.Summary, _ui.Commit.Body));
        Assert.StartsWith("Amending a1b2c3d · Fix rounding (2 hours ago)", Amend.Description, StringComparison.Ordinal);
        Assert.Equal("Amend a1b2c3d", _ui.Commit.CommitLabel); // nothing staged: a reword
        Assert.Null(_ui.Commit.Hint);

        Amend.IsAmending = false;

        Assert.Equal(("My draft", "draft body"), (_ui.Commit.Summary, _ui.Commit.Body));
        Assert.Equal("Stage changes to commit", _ui.Commit.CommitLabel);
    }

    [Fact]
    public async Task The_button_counts_staged_files_and_an_empty_summary_disables_it()
    {
        await StartAsync(Status(files: [Harness.StagedModified("a.txt"), Harness.StagedModified("b.txt")]));
        await TickAsync();

        Assert.Equal("Amend a1b2c3d with 2 files", _ui.Commit.CommitLabel);
        _ui.Commit.Summary = "";
        Assert.Equal("Enter a commit summary.", _ui.Commit.Hint);
    }

    [Fact]
    public async Task Amending_a_local_commit_runs_without_asking_and_clears_the_checkbox()
    {
        await StartAsync();
        _ui.Commit.Summary = "My draft";
        await TickAsync();
        _ui.Commit.Summary = "Fix rounding of transfers";
        _ui.H.Git.CommitHook = null;

        await _ui.Commit.CommitCommand.ExecuteAsync(null);

        Assert.Null(_ui.Overlay.Dialog);
        Assert.Equal((Harness.RepoA, "Fix rounding of transfers", "Body text"), Assert.Single(_ui.H.Git.AmendCalls));
        Assert.Equal("Amended a1b2c3d → e4f5a6b on main", _ui.State.Message);
        Assert.False(Amend.IsAmending);
        Assert.Equal("My draft", _ui.Commit.Summary);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_pushed_commit_is_amended_only_after_the_danger_confirmation(bool confirm)
    {
        await StartAsync();
        _ui.H.Git.RemoteBranchesWithHead.Add("origin/main");
        await TickAsync();

        var run = _ui.Commit.CommitCommand.ExecuteAsync(null);
        await Ui.UntilAsync(() => _ui.Overlay.Dialog is not null);
        var dialog = _ui.Overlay.Dialog!;
        Assert.True(dialog.IsDanger);
        Assert.Contains("already on origin/main", dialog.Callouts[0].Text);
        Assert.Contains("force push", dialog.Callouts[0].Text);
        dialog.Buttons.First(button => (button.Result == DialogViewModel.Confirmed) == confirm).Command.Execute(null);
        await run;

        Assert.Equal(confirm ? 1 : 0, _ui.H.Git.AmendCalls.Count);
        Assert.Equal(!confirm, Amend.IsAmending);
        if (confirm)
        {
            Assert.Equal("Force push…", _ui.Overlay.Toast?.Action?.Label);
        }
    }

    [Fact]
    public async Task An_unborn_branch_cannot_amend()
    {
        await StartAsync(Status(head: null, unborn: true));

        Assert.False(Amend.CanAmend);
        Assert.Equal("There is no commit to amend yet.", Amend.Tooltip);
        Amend.IsAmending = true;
        await Task.Delay(50);
        Assert.False(Amend.IsAmending);
    }

    [Fact]
    public async Task Head_moving_unticks_amend()
    {
        await StartAsync();
        await TickAsync();

        await SetHeadAsync("ffffffffffffffffffffffffffffffffffffffff");

        await Ui.UntilAsync(() => !Amend.IsAmending);
        Assert.Equal(string.Empty, _ui.Commit.Summary);
    }

    [Fact]
    public async Task The_amend_message_is_never_saved_as_the_draft()
    {
        await StartAsync();
        _ui.Commit.Summary = "My draft";
        await TickAsync();
        _ui.Commit.Summary = "Edited amend message";

        _ui.Commit.Dispose();

        Assert.NotEqual("Edited amend message", _ui.H.Git.Drafts.GetValueOrDefault(Harness.RepoA)?.Summary);
    }

    [Fact]
    public async Task The_palette_ticks_amend()
    {
        await StartAsync();
        var item = PaletteCommands.From(_ui.Toolbar, _ui.Sidebar, _ui.Workspace).Single(entry => entry.Label == "Amend last commit");

        item.Command.Execute(null);

        await Ui.UntilAsync(() => Amend.IsAmending);
        Assert.Equal("Fix rounding", _ui.Commit.Summary);
    }
}
