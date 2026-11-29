using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// The Changes pane's typed filter. Space-separated terms, all case-insensitive:
/// <list type="bullet">
/// <item><c>word</c>: the path contains it; every word must match.</item>
/// <item><c>*.cs</c>: a pattern on the file name (on the whole path when it has a <c>/</c>; <c>**</c> crosses folders);
/// a file matching any one pattern is shown.</item>
/// <item><c>is:untracked</c>: the row's status (modified, added, deleted, renamed, untracked, or new = added or untracked);
/// any one status is enough.</item>
/// <item><c>-term</c>: hides what the term matches.</item>
/// </list>
/// Pure and presentation-only.
/// </summary>
public sealed class ChangeFilter
{
    public const string Usage =
        "Filter the changed files (Esc clears):\n" +
        "  text          the path contains it; all words must match\n" +
        "  *.cs          a file name pattern; *.cs *.json shows either\n" +
        "  src/**/*.cs   a pattern on the whole path\n" +
        "  is:untracked  a status: modified, added, deleted, renamed, untracked, new\n" +
        "  -term         hides matches, e.g. -*.json or -is:untracked\n" +
        "Conflicted files are always shown.";

    private static readonly Dictionary<string, GitFileState[]> Statuses = new(StringComparer.OrdinalIgnoreCase)
    {
        ["modified"] = [GitFileState.Modified],
        ["added"] = [GitFileState.Added, GitFileState.Copied],
        ["deleted"] = [GitFileState.Deleted],
        ["renamed"] = [GitFileState.Renamed],
        ["untracked"] = [GitFileState.Untracked],
        ["new"] = [GitFileState.Added, GitFileState.Copied, GitFileState.Untracked]
    };

    private readonly List<Func<string, GitFileState, bool>> _words = [];
    private readonly List<Func<string, GitFileState, bool>> _patterns = [];
    private readonly List<Func<string, GitFileState, bool>> _statuses = [];
    private readonly List<Func<string, GitFileState, bool>> _exclusions = [];

    private ChangeFilter(string text)
    {
        foreach (var token in text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (token.Length > 1 && token[0] == '-')
            {
                var (_, test) = Term(token[1..]);
                _exclusions.Add(test);
                continue;
            }

            var (kind, match) = Term(token);
            (kind switch { TermKind.Pattern => _patterns, TermKind.Status => _statuses, _ => _words }).Add(match);
        }
    }

    /// <summary>True when the text has no terms: every file is shown.</summary>
    public bool IsEmpty => _words.Count + _patterns.Count + _statuses.Count + _exclusions.Count == 0;

    public static ChangeFilter Parse(string? text) => new(text ?? string.Empty);

    public bool Matches(ChangeEntryViewModel entry) => Matches(entry.Path, entry.State);

    public bool Matches(string path, GitFileState state) =>
        _words.All(test => test(path, state))
        && (_patterns.Count == 0 || _patterns.Any(test => test(path, state)))
        && (_statuses.Count == 0 || _statuses.Any(test => test(path, state)))
        && !_exclusions.Any(test => test(path, state));

    private enum TermKind
    {
        Word,
        Pattern,
        Status
    }

    private static (TermKind Kind, Func<string, GitFileState, bool> Test) Term(string token)
    {
        if (token.StartsWith("is:", StringComparison.OrdinalIgnoreCase) && Statuses.TryGetValue(token[3..], out var states))
        {
            return (TermKind.Status, (_, state) => states.Contains(state));
        }

        if (token.IndexOfAny(['*', '?']) >= 0)
        {
            var onPath = token.Contains('/');
            var regex = Glob(token);
            return (TermKind.Pattern, (path, _) => regex.IsMatch(onPath ? path : path[(path.LastIndexOf('/') + 1)..]));
        }

        return (TermKind.Word, (path, _) => path.Contains(token, StringComparison.OrdinalIgnoreCase));
    }

    // "*" stays within one folder, "**" crosses folders ("**/" also matches no folder at all), "?" is one character.
    private static Regex Glob(string pattern)
    {
        var body = Regex.Escape(pattern)
            .Replace(@"\*\*/", "\u0001", StringComparison.Ordinal)
            .Replace(@"\*\*", "\u0002", StringComparison.Ordinal)
            .Replace(@"\*", "[^/]*", StringComparison.Ordinal)
            .Replace(@"\?", "[^/]", StringComparison.Ordinal)
            .Replace("\u0001", "(?:.*/)?", StringComparison.Ordinal)
            .Replace("\u0002", ".*", StringComparison.Ordinal);
        return new Regex("^" + body + "$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }
}
