using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

/// <summary>Plan rules and the todo writer.</summary>
public sealed class RebasePlanTests
{
    private const string Folder = @"C:\repo\.git\gitgui-rebase-1";
    private const string Amend = "exec git commit --amend --allow-empty --no-verify --cleanup=whitespace -F 'C:/repo/.git/gitgui-rebase-1/";

    private static RebasePlan Plan(params RebasePlanStep[] steps) => new("start", "head", steps);

    private static RebasePlanStep Step(string id, RebaseAction action = RebaseAction.Pick, string? message = null) => new(id, action, message);

    private static string Todo(RebasePlan plan) => RebaseTodo.Write(plan, Folder).Todo;

    [Fact]
    public void Picks_are_written_in_plan_order_with_full_command_words()
    {
        Assert.Equal("pick bbb\npick aaa\n", Todo(Plan(Step("bbb"), Step("aaa"))));
    }

    [Fact]
    public void Drop_and_edit_are_their_own_commands()
    {
        Assert.Equal("drop aaa\nedit bbb\npick ccc\n", Todo(Plan(Step("aaa", RebaseAction.Drop), Step("bbb", RebaseAction.Edit), Step("ccc"))));
    }

    [Fact]
    public void Reword_is_a_pick_followed_by_an_amend_from_a_message_file()
    {
        var written = RebaseTodo.Write(Plan(Step("aaa", RebaseAction.Reword, "New subject\n\nBody"), Step("bbb")), Folder);

        Assert.Equal($"pick aaa\n{Amend}01.msg'\npick bbb\n", written.Todo);
        Assert.Equal([new RebaseMessageFile("C:/repo/.git/gitgui-rebase-1/01.msg", "New subject\n\nBody")], written.Messages);
    }

    [Fact]
    public void A_squash_group_is_fixups_then_one_amend_after_the_last_row()
    {
        var plan = Plan(Step("aaa", RebaseAction.Pick, "Both"), Step("bbb", RebaseAction.Squash), Step("ccc", RebaseAction.Fixup), Step("ddd"));

        Assert.Equal($"pick aaa\nfixup bbb\nfixup ccc\n{Amend}01.msg'\npick ddd\n", Todo(plan));
    }

    [Fact]
    public void A_fixup_only_group_keeps_the_first_message()
    {
        Assert.Equal("pick aaa\nfixup bbb\n", Todo(Plan(Step("aaa"), Step("bbb", RebaseAction.Fixup))));
    }

    [Fact]
    public void A_group_at_the_end_closes_after_its_last_row_and_drops_inside_stay_in_place()
    {
        var plan = Plan(Step("aaa", RebaseAction.Edit, "Joined"), Step("xxx", RebaseAction.Drop), Step("bbb", RebaseAction.Squash));

        Assert.Equal($"edit aaa\ndrop xxx\nfixup bbb\n{Amend}01.msg'\n", Todo(plan));
    }

    [Fact]
    public void Several_messages_get_numbered_files()
    {
        var written = RebaseTodo.Write(Plan(Step("aaa", RebaseAction.Reword, "One"), Step("bbb", RebaseAction.Reword, "Two")), Folder);

        Assert.Equal(["01.msg", "02.msg"], written.Messages.Select(file => file.Path[^6..]));
        Assert.Equal(["One", "Two"], written.Messages.Select(file => file.Message));
    }

    [Fact]
    public void Message_paths_with_quotes_and_spaces_are_quoted_for_the_shell()
    {
        var todo = RebaseTodo.Write(Plan(Step("aaa", RebaseAction.Reword, "x")), @"C:\it's a repo\.git\gitgui-rebase-1").Todo;

        Assert.Contains(@"-F 'C:/it'\''s a repo/.git/gitgui-rebase-1/01.msg'", todo, StringComparison.Ordinal);
    }

    [Fact]
    public void Messages_keep_unicode_and_leading_hashes()
    {
        var message = "#123 Fix é\n\n# not a comment";
        Assert.Equal(message, RebaseTodo.Write(Plan(Step("aaa", RebaseAction.Reword, message)), Folder).Messages[0].Message);
    }

    [Fact]
    public void Folding_targets_the_nearest_kept_row_above()
    {
        var steps = new[] { Step("aaa"), Step("bbb", RebaseAction.Drop), Step("ccc", RebaseAction.Squash), Step("ddd", RebaseAction.Fixup) };

        Assert.Equal(0, RebasePlanRules.FoldTarget(steps, 2));
        Assert.Equal(0, RebasePlanRules.FoldTarget(steps, 3));
        Assert.Equal([2, 3], RebasePlanRules.FoldedInto(steps, 0));
        Assert.True(RebasePlanRules.NeedsMessage(steps, 0));
    }

    [Fact]
    public void A_fold_with_nothing_kept_above_is_a_problem()
    {
        Assert.Equal("Nothing above to fold bbbbbbb into", RebasePlanRules.Problem(Plan(Step("aaa", RebaseAction.Drop), Step("bbbbbbbbbb", RebaseAction.Squash))));
        Assert.Equal("Every commit is dropped. Keep at least one", RebasePlanRules.Problem(Plan(Step("aaa", RebaseAction.Drop))));
        Assert.Null(RebasePlanRules.Problem(Plan(Step("aaa"), Step("bbb", RebaseAction.Fixup))));
    }

    [Fact]
    public void Only_all_picks_in_the_original_order_is_unchanged()
    {
        string[] original = ["aaa", "bbb"];

        Assert.True(RebasePlanRules.IsUnchanged(Plan(Step("aaa"), Step("bbb")), original));
        Assert.False(RebasePlanRules.IsUnchanged(Plan(Step("bbb"), Step("aaa")), original));
        Assert.False(RebasePlanRules.IsUnchanged(Plan(Step("aaa"), Step("bbb", RebaseAction.Drop)), original));
        Assert.False(RebasePlanRules.IsUnchanged(Plan(Step("aaa", RebaseAction.Pick, "new"), Step("bbb")), original));
    }

    [Fact]
    public void The_combined_message_joins_trimmed_messages_with_a_blank_line()
    {
        Assert.Equal("One\n\nTwo\nbody", RebasePlanRules.CombinedMessage(["One\n", "", "  Two\nbody  "]));
    }

    [Fact]
    public void Counts_describe_the_plan()
    {
        var plan = Plan(Step("a"), Step("b", RebaseAction.Squash), Step("c", RebaseAction.Reword, "x"), Step("d", RebaseAction.Drop), Step("e", RebaseAction.Edit), Step("f", RebaseAction.Fixup));

        Assert.Equal(new RebasePlanCounts(6, 3) { Reworded = 1, Squashed = 2, Dropped = 1, EditStops = 1 }, RebasePlanRules.Count(plan));
    }

    [Theory]
    [InlineData("pick abc123 subject", "pick", "abc123", false)]
    [InlineData("p abc123", "pick", "abc123", false)]
    [InlineData("f -C abc123 subject", "fixup", "abc123", false)]
    [InlineData("d abc123", "drop", "abc123", false)]
    [InlineData("exec git commit --amend --allow-empty -F '/r/.git/gitgui-rebase-1/01.msg'", "exec", null, true)]
    [InlineData("x make test", "exec", null, false)]
    [InlineData("break", "break", null, false)]
    public void Todo_lines_are_read_back(string line, string command, string? id, bool appExec)
    {
        Assert.Equal(new RebaseTodoLine(command, id, appExec), RebaseTodo.Read(line));
    }

    [Fact]
    public void Comments_blank_lines_and_app_execs_are_not_steps()
    {
        var steps = RebaseTodo.Steps(["# comment", "", "; other comment", "pick aaa", $"{Amend}01.msg'", "fixup bbb"]);

        Assert.Equal(["aaa", "bbb"], steps.Select(step => step.CommitId));
    }

    [Fact]
    public void Skipping_a_group_head_removes_its_message_line()
    {
        var todo = $"fixup bbb\ndrop ccc\n{Amend}01.msg'\npick ddd\n";

        Assert.Equal("fixup bbb\ndrop ccc\npick ddd\n", RebaseTodo.WithoutSkippedMessage("pick zzz\npick aaa\n", todo));
        Assert.Null(RebaseTodo.WithoutSkippedMessage("pick aaa\nfixup bbb\n", $"{Amend}01.msg'\n"));
        Assert.Null(RebaseTodo.WithoutSkippedMessage("pick aaa\n", $"pick ddd\n{Amend}01.msg'\n"));
    }

    [Fact]
    public void Plan_progress_counts_without_message_lines_and_reads_the_current_action()
    {
        var exec = Amend + "01.msg'";

        Assert.Equal((2, 4, RebaseAction.Reword), OperationFiles.PlanProgress("pick a\npick b\n", $"{exec}\nfixup c\npick d\n"));
        Assert.Equal((3, 4, RebaseAction.Squash), OperationFiles.PlanProgress("pick a\npick b\nfixup c\n", $"{exec}\npick d\n"));
        Assert.Equal((3, 4, RebaseAction.Fixup), OperationFiles.PlanProgress("pick a\npick b\nfixup c\n", "pick d\n"));
        Assert.Equal((1, 2, RebaseAction.Edit), OperationFiles.PlanProgress("edit a\n", "pick b\n"));
        Assert.Equal((1, 1, RebaseAction.Reword), OperationFiles.PlanProgress($"pick a\n{exec}\n", ""));
        Assert.Null(OperationFiles.PlanProgress(null, "pick a\n"));
    }
}
