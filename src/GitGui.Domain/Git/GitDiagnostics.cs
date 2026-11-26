using System.Text.RegularExpressions;

namespace GitGui.Domain.Git;

public static partial class GitDiagnostics
{
    /// <summary>Removes credentials embedded in URLs before output is logged or displayed.</summary>
    public static string Sanitize(string text) => UrlCredentials().Replace(text, "${scheme}***@");

    [GeneratedRegex(@"(?<scheme>[A-Za-z][A-Za-z0-9+.\-]*://)[^/\s@]+@")]
    private static partial Regex UrlCredentials();
}
