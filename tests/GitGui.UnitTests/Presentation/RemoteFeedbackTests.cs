using GitGui.App.ViewModels;
using GitGui.Application.Remote;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>Fetch/pull/push toasts, refusals as warnings, tooltips and the status bar's fetch time.</summary>
public sealed class RemoteFeedbackTests
{
    private readonly Ui _ui = new();

    private async Task OpenAsync(GitRepositoryBranchStatus branch)
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status() with { Branch = branch });
        await _ui.H.Sessions.OpenAsync(Harness.RepoA);
    }

    [Theory]
    [InlineData(0, "Fetched origin · no new commits")]
    [InlineData(1, "Fetched origin · 1 branch updated")]
    [InlineData(3, "Fetched origin · 3 branches updated")]
    public async Task Fetch_says_what_it_brought_in(int updated, string expected)
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 0, 0));
        _ui.H.Git.FetchUpdates = updated;

        await _ui.Remote.FetchCommand.ExecuteAsync(null);

        Assert.Equal(expected, _ui.State.Message);
    }

    [Fact]
    public async Task Pull_and_publish_toasts_name_the_branch_and_remote()
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 0, 2));
        _ui.H.Git.PullMoves = false;
        await _ui.Remote.PullCommand.ExecuteAsync(null);
        Assert.Equal("main is up to date with origin", _ui.State.Message);

        _ui.H.Git.Statuses[Harness.RepoA] = Harness.Status() with { Branch = new GitRepositoryBranchStatus("topic", null, 0, 0) { HeadId = "abc" } };
        await _ui.H.Sessions.RefreshAsync();
        await _ui.Remote.PushCommand.ExecuteAsync(null);
        Assert.Equal("Published topic to origin and set it as the upstream", _ui.State.Message);
    }

    [Fact]
    public async Task Nothing_to_push_is_explained_on_the_disabled_button()
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 0, 0));

        Assert.False(_ui.Remote.PushCommand.CanExecute(null));
        Assert.Equal("Nothing to push · main is up to date with origin/main", _ui.Remote.PushTooltip);
        Assert.False(_ui.Remote.HasPushBadge);
    }

    [Fact]
    public async Task Available_buttons_explain_what_they_do_including_fast_forward_only_pull()
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 1, 2));

        Assert.StartsWith("Pull (fast-forward only): brings in origin/main's new commits", _ui.Remote.PullTooltip);
        Assert.Contains("Never forced", _ui.Remote.PushTooltip);
        Assert.Equal("Download remote changes without changing your files", _ui.Remote.FetchTooltip);
    }

    [Fact]
    public async Task A_git_refusal_is_a_warning_with_its_output_in_details()
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 1, 1));
        _ui.H.Git.PushFailure = new GitCommandException("Push was refused: the remote has commits you do not have.", new GitCommandResult(1, "", " ! [rejected] main -> main (fetch first)"), isRefusal: true);

        await _ui.Remote.PushCommand.ExecuteAsync(null);

        Assert.Equal(MessageSeverity.Warning, _ui.State.Severity);
        Assert.Contains("[rejected]", _ui.State.Details);
    }

    [Fact]
    public async Task Other_failures_stay_errors()
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 0, 0));
        _ui.H.Git.FetchFailure = new GitCommandException("Fetch failed: the remote could not be reached.", new GitCommandResult(128, "", "Could not resolve host"));

        await _ui.Remote.FetchCommand.ExecuteAsync(null);

        Assert.True(_ui.State.IsError);
    }

    [Fact]
    public async Task The_status_bar_shows_when_this_session_last_fetched_and_push_does_not_count()
    {
        await OpenAsync(new GitRepositoryBranchStatus("main", "origin/main", 1, 0));
        Assert.Equal("origin", _ui.StatusBar.Remote);

        await _ui.Remote.PushCommand.ExecuteAsync(null);
        Assert.Equal("origin", _ui.StatusBar.Remote);

        await _ui.Remote.FetchCommand.ExecuteAsync(null);
        Assert.Equal("origin · fetched just now", _ui.StatusBar.Remote);

        _ui.H.Git.AddRepository(Harness.RepoB, Harness.Status() with { Branch = new GitRepositoryBranchStatus("main", "origin/main", 0, 0) });
        await _ui.H.Sessions.OpenAsync(Harness.RepoB);
        Assert.Equal("origin", _ui.StatusBar.Remote); // another repository: not fetched yet
    }

    [Theory]
    [InlineData("origin/main", new[] { "origin", "upstream" }, "origin")]
    [InlineData("team/x/main", new[] { "team", "team/x" }, "team/x")] // longest matching remote
    [InlineData(null, new[] { "upstream", "origin" }, "origin")]
    [InlineData(null, new[] { "fork" }, "fork")]
    public void The_remote_named_in_messages_comes_from_the_upstream_or_falls_back_to_origin(string? upstream, string[] remotes, string expected) =>
        Assert.Equal(expected, RemoteText.RemoteOf(new GitRepositoryBranchStatus("main", upstream, 0, 0), remotes));
}
