using System.Text;

namespace GitGui.Domain.Git;

/// <summary>A message file the todo's <c>exec</c> line reads: <see cref="Path"/> and the text to write to it.</summary>
public sealed record RebaseMessageFile(string Path, string Message);

/// <summary>A plan written as Git's todo text, plus the message files its <c>exec</c> lines read.</summary>
public sealed record RebaseTodoText(string Todo, IReadOnlyList<RebaseMessageFile> Messages);

/// <summary>One line of a todo or done list, read back: the full command word and the commit it names, if any.</summary>
public sealed record RebaseTodoLine(string Command, string? CommitId, bool IsAppExec)
{
    /// <summary>A line that counts as a step of the plan: any command except the app's own message lines.</summary>
    public bool IsStep => !IsAppExec;
}

/// <summary>
/// Turns a <see cref="RebasePlan"/> into the todo Git runs. Full ids and full
/// command words, so <c>rebase.abbreviateCommands</c>, <c>rebase.instructionFormat</c> and <c>core.commentChar</c> don't
/// matter; dropped commits are <c>drop</c> lines, so <c>rebase.missingCommitsCheck=error</c> is satisfied. A new message
/// is applied by an <c>exec git commit --amend -F &lt;file&gt;</c> after its group, so Git never opens an editor.
/// </summary>
public static class RebaseTodo
{
    /// <summary>The folder name prefix (in the worktree's Git directory) that holds a run's message files.</summary>
    public const string FolderPrefix = "gitgui-rebase-";

    private const string AmendCommand = "exec git commit --amend --allow-empty --no-verify --cleanup=whitespace -F ";

    private static readonly Dictionary<string, string> Commands = new(StringComparer.Ordinal)
    {
        ["p"] = "pick", ["r"] = "reword", ["e"] = "edit", ["s"] = "squash", ["f"] = "fixup", ["x"] = "exec", ["d"] = "drop",
        ["b"] = "break", ["l"] = "label", ["t"] = "reset", ["m"] = "merge", ["u"] = "update-ref"
    };

    /// <summary>Writes <paramref name="plan"/>; message files are named <c>NN.msg</c> in <paramref name="messageFolder"/>.</summary>
    public static RebaseTodoText Write(RebasePlan plan, string messageFolder)
    {
        var steps = plan.Steps;
        var todo = new StringBuilder();
        List<RebaseMessageFile> messages = [];
        string? pending = null;

        void Close()
        {
            if (pending is null)
            {
                return;
            }

            var path = Path(messageFolder, messages.Count + 1);
            messages.Add(new RebaseMessageFile(path, pending));
            todo.Append(AmendCommand).Append(Quote(path)).Append('\n');
            pending = null;
        }

        for (var i = 0; i < steps.Count; i++)
        {
            var step = steps[i];
            if (step.IsKept && !step.Folds)
            {
                Close();
                pending = RebasePlanRules.NeedsMessage(steps, i) ? step.Message : null;
            }

            todo.Append(Command(step.Action)).Append(' ').Append(step.CommitId).Append('\n');
        }

        Close();
        return new RebaseTodoText(todo.ToString(), messages);
    }

    /// <summary>Reads one line of <c>git-rebase-todo</c> or <c>done</c>; null for a blank line, a comment or an unknown command.</summary>
    public static RebaseTodoLine? Read(string line)
    {
        var trimmed = line.Trim();
        var space = trimmed.IndexOf(' ');
        var word = space < 0 ? trimmed : trimmed[..space];
        var command = Commands.TryGetValue(word, out var full) ? full : word;
        if (!Commands.ContainsValue(command))
        {
            return null;
        }

        var rest = space < 0 ? "" : trimmed[(space + 1)..].TrimStart();
        if (command == "exec")
        {
            return new RebaseTodoLine(command, null, rest.Contains(FolderPrefix, StringComparison.Ordinal) && rest.StartsWith("git commit --amend", StringComparison.Ordinal));
        }

        var argument = rest.Split(' ', 2)[0];
        if (command is "fixup" && argument is "-C" or "-c")
        {
            argument = rest.Split(' ', 3) is { Length: > 1 } parts ? parts[1] : "";
        }

        return new RebaseTodoLine(command, command is "pick" or "reword" or "edit" or "squash" or "fixup" or "drop" ? argument : null, false);
    }

    /// <summary>The lines of a todo or done list that count as plan steps.</summary>
    public static IReadOnlyList<RebaseTodoLine> Steps(IEnumerable<string> lines) =>
        lines.Select(Read).OfType<RebaseTodoLine>().Where(line => line.IsStep).ToList();

    /// <summary>
    /// The todo without the message line of the group whose head is being skipped, or null when there is none to remove.
    /// Without this, Skip would leave the line behind and the new message would land on the commit before. Skipping a
    /// folded row keeps the line: the group's message still belongs to its head.
    /// </summary>
    public static string? WithoutSkippedMessage(string done, string todo)
    {
        var last = done.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n').Select(Read).OfType<RebaseTodoLine>().LastOrDefault();
        if (last is not { Command: "pick" or "edit" or "reword" })
        {
            return null;
        }

        var lines = todo.Replace("\r", string.Empty, StringComparison.Ordinal).Split('\n').ToList();
        for (var i = 0; i < lines.Count; i++)
        {
            switch (Read(lines[i]))
            {
                case null:
                case { Command: "fixup" or "squash" or "drop" }:
                    continue;
                case { IsAppExec: true }:
                    lines.RemoveAt(i);
                    return string.Join('\n', lines);
                default:
                    return null;
            }
        }

        return null;
    }

    private static string Command(RebaseAction action) => action switch
    {
        RebaseAction.Edit => "edit",
        RebaseAction.Squash or RebaseAction.Fixup => "fixup",
        RebaseAction.Drop => "drop",
        _ => "pick"
    };

    private static string Path(string folder, int number) => $"{folder.Replace('\\', '/').TrimEnd('/')}/{number:00}.msg";

    /// <summary>Single-quoted for Git's shell: a quote inside becomes <c>'\''</c>.</summary>
    private static string Quote(string value) => "'" + value.Replace("'", "'\\''", StringComparison.Ordinal) + "'";
}
