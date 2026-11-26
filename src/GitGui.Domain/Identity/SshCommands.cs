using System.Text;

namespace GitGui.Domain.Identity;

/// <summary>Splits an ssh command (<c>core.sshCommand</c>, <c>GIT_SSH_COMMAND</c>) into words the way the shell Git
/// runs it with does: whitespace separates, single quotes are literal, double quotes allow <c>\"</c> and <c>\\</c>, and a
/// backslash outside quotes escapes the next character.</summary>
public static class SshCommands
{
    /// <summary>The words of <paramref name="command"/>; empty when it has none.</summary>
    public static IReadOnlyList<string> Split(string command)
    {
        var words = new List<string>();
        var word = new StringBuilder();
        var inWord = false;
        var quote = '\0';
        for (var i = 0; i < command.Length; i++)
        {
            var c = command[i];
            if (quote == '\0' && char.IsWhiteSpace(c))
            {
                Flush(words, word, ref inWord);
                continue;
            }

            inWord = true;
            if (c == quote)
            {
                quote = '\0';
            }
            else if (quote == '\0' && c is '\'' or '"')
            {
                quote = c;
            }
            else
            {
                i = AppendCharacter(command, i, quote, word);
            }
        }

        Flush(words, word, ref inWord);
        return words;
    }

    // A backslash escapes the next character outside quotes, and only \ " $ ` inside double quotes; never in single quotes.
    private static int AppendCharacter(string command, int i, char quote, StringBuilder word)
    {
        var escapes = command[i] == '\\' && i + 1 < command.Length
            && (quote == '\0' || (quote == '"' && command[i + 1] is '\\' or '"' or '$' or '`'));
        word.Append(escapes ? command[++i] : command[i]);
        return i;
    }

    private static void Flush(List<string> words, StringBuilder word, ref bool inWord)
    {
        if (inWord)
        {
            words.Add(word.ToString());
        }

        word.Clear();
        inWord = false;
    }
}
