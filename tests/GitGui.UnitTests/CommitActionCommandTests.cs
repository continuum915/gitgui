using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>The cherry-pick, revert and reset commands, sequence progress, candidates and outcomes.</summary>
public sealed class CommitActionCommandTests
{
    private const string A = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string B = "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";
    private const string C = "cccccccccccccccccccccccccccccccccccccccc";

    // As History lists them: C is the newest, A the oldest.
    private static readonly string[] NewestFirst = [C, B, A];

    [Fact]
    public void Cherry_pick_applies_oldest_first_whatever_the_tick_order()
    {
        var arguments = CommitActionCommand.CherryPick(new CherryPickRequest([C, A, B], false, false), NewestFirst);

        Assert.Equal($"cherry-pick --empty=drop {A} {B} {C}", string.Join(' ', arguments));
    }

    [Fact]
    public void Cherry_pick_adds_the_source_line_and_ignores_repeated_ids()
    {
        var arguments = CommitActionCommand.CherryPick(new CherryPickRequest([B, B], true, false), NewestFirst);

        Assert.Equal($"cherry-pick --empty=drop -x {B}", string.Join(' ', arguments));
    }

    [Theory]
    [InlineData("2.44.2", false)]
    [InlineData("2.45.0", true)]
    [InlineData("2.56.0.windows.4", true)]
    [InlineData(null, true)]
    public void Drop_empty_needs_git_2_45(string? version, bool expected)
    {
        Assert.Equal(expected, CommitActionSupport.CanDropEmpty(version));
        var arguments = CommitActionCommand.CherryPick(new CherryPickRequest([A], false, false), NewestFirst, CommitActionSupport.CanDropEmpty(version));
        Assert.Equal(expected, arguments.Contains("--empty=drop"));
    }

    [Theory]
    [InlineData("--abort")]
    [InlineData("HEAD~1")]
    [InlineData("dddddddddddddddddddddddddddddddddddddddd")]
    public void Cherry_pick_refuses_ids_that_are_options_expressions_or_not_listed(string id) =>
        Assert.Throws<ArgumentException>(() => CommitActionCommand.CherryPick(new CherryPickRequest([id], false, false), NewestFirst));

    [Fact]
    public void Cherry_pick_needs_a_commit() =>
        Assert.Throws<ArgumentException>(() => CommitActionCommand.CherryPick(new CherryPickRequest([], false, false), NewestFirst));

    [Fact]
    public void Revert_keeps_gits_message_and_names_the_mainline_for_a_merge()
    {
        Assert.Equal($"revert --no-edit {A}", string.Join(' ', CommitActionCommand.Revert(new RevertRequest(A, null))));
        Assert.Equal($"revert --no-edit -m 1 {A}", string.Join(' ', CommitActionCommand.Revert(new RevertRequest(A, 1))));
        Assert.Throws<ArgumentException>(() => CommitActionCommand.Revert(new RevertRequest(A, 0)));
        Assert.Throws<ArgumentException>(() => CommitActionCommand.Revert(new RevertRequest("-n", null)));
    }

    [Theory]
    [InlineData(ResetMode.Soft, "--soft")]
    [InlineData(ResetMode.Mixed, "--mixed")]
    [InlineData(ResetMode.Hard, "--hard")]
    public void Reset_names_its_mode(ResetMode mode, string flag) =>
        Assert.Equal($"reset {flag} {A}", string.Join(' ', CommitActionCommand.Reset(new ResetRequest(A, mode, false))));

    [Theory]
    [InlineData("pick 86f637d f2\npick 948c969 f3\n", "86f637d0123", 1)]
    [InlineData("revert 86f637d f2\r\nrevert 948c969 f3\r\nrevert 1111111 f4\r\n", "86f637daaaa", 2)]
    [InlineData("pick 86f637d f2\n", "86f637d0123", 0)]
    [InlineData("pick 1234567 old list\npick 948c969 f3\n", "86f637d0123", 0)]
    [InlineData(null, "86f637d0123", 0)]
    [InlineData("pick 86f637d f2\npick 948c969 f3\n", null, 0)]
    public void The_remaining_count_comes_from_the_todo_list_when_it_starts_at_the_current_commit(string? todo, string? current, int expected) =>
        Assert.Equal(expected, OperationFiles.SequencerRemaining(todo, current));

    [Fact]
    public void Candidates_flag_applied_commits_and_merges()
    {
        const char F = '\u001f';
        var output =
            $"+{F}{C}{F}Ann{F}2026-11-20T10:00:00+01:00{F}{B}{F}{F}newest\0" +
            $"\n={F}{B}{F}Bob{F}2026-11-19T10:00:00+01:00{F}{A}{F}{F}already there\0" +
            $"\n+{F}{A}{F}Cy{F}2026-11-18T10:00:00+01:00{F}{C} {B}{F}{F}Merge branch 'x'\0";

        var candidates = CommitActionText.ParseCandidates(output);

        Assert.Equal([C, B, A], candidates.Select(candidate => candidate.Commit.Id));
        Assert.Equal([false, true, false], candidates.Select(candidate => candidate.AlreadyApplied));
        Assert.Equal([false, false, true], candidates.Select(candidate => candidate.IsMerge));
        Assert.Equal([true, false, false], candidates.Select(candidate => candidate.CanPick));
        Assert.Equal("Ann", candidates[0].Commit.AuthorName);
    }

    [Fact]
    public void The_preview_replays_ticked_candidates_oldest_first()
    {
        var preview = new CherryPickPreview(
            NewestFirst.Select(id => new CherryPickCandidate(new GitCommitSummary(id, "s" + id[0], "x", DateTimeOffset.MinValue, [A]), false, false)).ToList(),
            "head",
            false,
            null,
            null);

        Assert.Equal([A, C], CommitActionText.OldestFirst(preview, [C, A]).Select(commit => commit.Id));
        Assert.Throws<ArgumentException>(() => CommitActionText.OldestFirst(preview, ["dddd"]));
    }

    private static readonly GitCommandResult Ok = new(0, string.Empty, string.Empty);
    private static readonly GitCommandResult Failed = new(1, string.Empty, "error: could not apply");

    private static SequenceOutcomeReader.After After(string? head, string? marker, string[]? conflicts = null, bool staged = false, int remaining = 0, int added = 0) =>
        new(head, marker, conflicts ?? []) { HasStagedChanges = staged, Remaining = remaining, Added = added };

    [Fact]
    public void A_finished_run_is_replayed_and_counts_what_it_added()
    {
        var before = new SequenceOutcomeReader.Before(GitOperationKind.CherryPick, "h1", null, 3);

        var result = SequenceOutcomeReader.Classify(before, After("h2", null, added: 2), Ok, "cherry-pick");

        Assert.Equal((RebaseOutcome.Replayed, 3, 3, 2), (result.Outcome, result.Step, result.Total, result.Added));
    }

    [Fact]
    public void A_run_whose_commits_were_all_dropped_is_up_to_date() =>
        Assert.Equal(
            RebaseOutcome.UpToDate,
            SequenceOutcomeReader.Classify(new(GitOperationKind.CherryPick, "h1", null, 1), After("h1", null), Ok, "cherry-pick").Outcome);

    [Fact]
    public void A_stop_reports_its_step_from_the_remaining_count()
    {
        var before = new SequenceOutcomeReader.Before(GitOperationKind.CherryPick, "h1", null, 3);

        var result = SequenceOutcomeReader.Classify(before, After("h2", "c2", ["a.txt"], remaining: 1, added: 1), Failed, "cherry-pick");

        Assert.Equal((RebaseOutcome.Stopped, 2, 3), (result.Outcome, result.Step, result.Total));
        Assert.Equal("a.txt", Assert.Single(result.ConflictPaths));
    }

    [Fact]
    public void A_start_that_moved_nothing_and_paused_nothing_is_a_refusal()
    {
        var before = new SequenceOutcomeReader.Before(GitOperationKind.CherryPick, "h1", null, 1);
        var dirty = new GitCommandResult(128, string.Empty, "error: Your local changes to the following files would be overwritten by merge");

        var refusal = Assert.Throws<GitCommandException>(() => SequenceOutcomeReader.Classify(before, After("h1", null), dirty, "cherry-pick"));

        Assert.True(refusal.IsRefusal);
        Assert.Contains("would overwrite uncommitted changes", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_continue_with_conflicts_left_is_a_refusal_but_an_empty_pick_is_its_own_outcome()
    {
        var before = new SequenceOutcomeReader.Before(GitOperationKind.Revert, "h1", "c1", 0);

        var refusal = Assert.Throws<GitCommandException>(() => SequenceOutcomeReader.Classify(before, After("h1", "c1", ["a.txt"]), Failed, "continue the revert"));
        var empty = SequenceOutcomeReader.Classify(before, After("h1", "c1"), Failed, "continue the revert");
        var staged = Assert.Throws<GitCommandException>(() => SequenceOutcomeReader.Classify(before, After("h1", "c1", staged: true), Failed, "continue the revert"));

        Assert.True(refusal.IsRefusal);
        Assert.True(staged.IsRefusal);
        Assert.Equal((RebaseOutcome.Empty, 0, 0), (empty.Outcome, empty.Step, empty.Total));
    }

    [Fact]
    public void A_sequence_that_gave_up_after_moving_head_is_an_error_not_a_refusal()
    {
        var before = new SequenceOutcomeReader.Before(GitOperationKind.CherryPick, "h1", null, 2);

        var error = Assert.Throws<GitCommandException>(() => SequenceOutcomeReader.Classify(before, After("h2", null, added: 1), Failed, "cherry-pick"));

        Assert.False(error.IsRefusal);
        Assert.Contains("after adding 1 commit", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void An_empty_pick_after_continue_says_to_skip_it()
    {
        var result = new RebaseResult(RebaseOutcome.Empty, 0, 0, []);
        var operation = new GitOperationProgress(GitOperationKind.CherryPick) { CurrentCommitId = A, Source = "aaaaaaa" };

        Assert.Equal("aaaaaaa has no changes left after your resolution", GitGui.Application.Rebase.ContinueWorkflow.Message(result, operation));
        Assert.Contains("Skip", Assert.Single(GitGui.Application.Rebase.RebaseMessages.Warnings(result)), StringComparison.Ordinal);
    }

    [Fact]
    public void Continue_and_skip_that_finish_are_replayed_even_without_moving_head() =>
        Assert.Equal(
            RebaseOutcome.Replayed,
            SequenceOutcomeReader.Classify(new(GitOperationKind.CherryPick, "h1", "c1", 0), After("h1", null), Ok, "skip").Outcome);
}
