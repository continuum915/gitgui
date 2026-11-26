using System.Globalization;
using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Pure reading of the small state files Git writes during a merge, rebase, cherry-pick or revert.</summary>
public static partial class OperationFiles
{
    /// <summary>
    /// The branch, tag or commit named on MERGE_MSG's first line ("Merge branch 'feature'", "Merge remote-tracking branch
    /// 'origin/main'", "Merge branch 'x' into main"); null when the line has another shape (a hand-edited message).
    /// </summary>
    public static string? MergeSource(string? message)
    {
        var first = message?.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n')[0] ?? string.Empty;
        var match = MergeLine().Match(first);
        return match.Success ? match.Groups[1].Value : null;
    }

    /// <summary>A rebase's head-name ("refs/heads/feature") as a branch name; null for "detached HEAD" or nothing.</summary>
    public static string? BranchName(string? headName)
    {
        var name = headName?.Trim();
        return string.IsNullOrEmpty(name) || !name.StartsWith("refs/heads/", StringComparison.Ordinal) ? null : name["refs/heads/".Length..];
    }

    /// <summary>A step counter file ("3\n"); 0 when missing or not a number.</summary>
    public static int Number(string? text) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : 0;

    /// <summary>
    /// <c>git name-rev --name-only</c> output as a ref the user knows: "remotes/origin/main" → "origin/main", "main~2" kept.
    /// Null for "undefined" or nothing.
    /// </summary>
    public static string? RefName(string? nameRev)
    {
        var name = nameRev?.Trim();
        if (string.IsNullOrEmpty(name) || name == "undefined")
        {
            return null;
        }

        return name.StartsWith("remotes/", StringComparison.Ordinal) ? name["remotes/".Length..] : name;
    }

    /// <summary>
    /// A merge-backend rebase's progress in plan terms, from its <c>done</c> and <c>git-rebase-todo</c> files: the app's
    /// message lines are not steps, and the current step's action is read back (a pick followed by a message line is a
    /// reword; a fixup whose group ends with one is a squash). Null when <paramref name="done"/> is missing.
    /// </summary>
    public static (int Step, int Total, RebaseAction? Current)? PlanProgress(string? done, string? todo)
    {
        if (done is null)
        {
            return null;
        }

        var doneLines = Lines(done).Select(RebaseTodo.Read).OfType<RebaseTodoLine>().ToList();
        var todoLines = Lines(todo).Select(RebaseTodo.Read).OfType<RebaseTodoLine>().ToList();
        var step = doneLines.Count(line => line.IsStep);
        var total = step + todoLines.Count(line => line.IsStep);
        var current = doneLines.Count == 0 ? null : CurrentAction(doneLines[^1], todoLines);
        return (step, total, current);
    }

    /// <summary>
    /// How many commits of a cherry-pick or revert sequence come after the current one: <c>sequencer/todo</c> lists the
    /// current commit first ("pick a1b2c3d subject"), so lines − 1. 0 when there is no list, or when its first commit is not
    /// <paramref name="currentId"/> (a list left behind by an earlier sequence while a single commit is being applied).
    /// </summary>
    public static int SequencerRemaining(string? todo, string? currentId)
    {
        var lines = Lines(todo).Select(line => line.Trim()).Where(line => line.Length > 0 && !line.StartsWith('#')).ToList();
        if (lines.Count == 0 || string.IsNullOrEmpty(currentId))
        {
            return 0;
        }

        var first = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
        var matches = first.Length >= 2 && first[1].Length >= 4 && currentId.StartsWith(first[1], StringComparison.OrdinalIgnoreCase);
        return matches ? lines.Count - 1 : 0;
    }

    private static RebaseAction? CurrentAction(RebaseTodoLine last, IReadOnlyList<RebaseTodoLine> todo) => last switch
    {
        { IsAppExec: true } or { Command: "reword" } => RebaseAction.Reword,
        { Command: "edit" } => RebaseAction.Edit,
        { Command: "drop" } => RebaseAction.Drop,
        { Command: "pick" } => todo.FirstOrDefault()?.IsAppExec == true ? RebaseAction.Reword : RebaseAction.Pick,
        { Command: "fixup" or "squash" } => GroupEndsWithMessage(todo) ? RebaseAction.Squash : RebaseAction.Fixup,
        _ => null
    };

    private static bool GroupEndsWithMessage(IEnumerable<RebaseTodoLine> todo) =>
        todo.SkipWhile(line => line.Command is "fixup" or "squash" or "drop").FirstOrDefault()?.IsAppExec == true;

    private static IEnumerable<string> Lines(string? text) =>
        (text ?? string.Empty).Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n');

    /// <summary>The first 7 characters of an object id, the length the rest of the app shows.</summary>
    public static string? ShortId(string? id) => id?.Trim() is { Length: > 0 } trimmed ? trimmed[..Math.Min(7, trimmed.Length)] : null;

    [GeneratedRegex("^Merge (?:remote-tracking )?(?:branch|branches|tag|commit) '([^']+)'", RegexOptions.CultureInvariant)]
    private static partial Regex MergeLine();
}
