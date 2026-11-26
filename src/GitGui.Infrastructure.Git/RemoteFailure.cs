using System.Text.RegularExpressions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>
/// Turns the common remote-operation failures into an actionable sentence. Full output stays in the details, without the
/// redrawn progress lines of a <c>--progress</c> run. Public so the unit tests can feed it recorded output.
/// </summary>
public static partial class RemoteFailure
{
    // Git's word for a lease that no longer holds: "! [rejected] main -> main (stale info)".
    private const string StaleInfo = "stale info";

    private static readonly (string[] Markers, string Advice, bool Refusal)[] Known =
    [
        (["Authentication failed", "could not read Username", "could not read Password", "terminal prompts disabled", "Permission denied (publickey", "Host key verification failed"],
            "authentication is required. This app cannot answer terminal prompts: sign in through Git Credential Manager or load your SSH key into an agent, then try again.", false),
        // A force-with-lease whose expected commit is no longer the remote's: checked before the generic rejections.
        ([StaleInfo],
            "the remote branch changed since you last fetched. Nothing was changed. Fetch and check what you would overwrite.", true),
        (["non-fast-forward", "fetch first", "tip of your current branch is behind"],
            "the remote has commits you do not have. Nothing was changed. Pull, then push again, or force push to replace them.", true),
        (["Not possible to fast-forward", "diverging branches", "have diverged"],
            "your branch and its upstream have diverged. Nothing was changed. Merge the upstream to combine them.", true),
        (["would be overwritten by merge"],
            "local uncommitted changes would be overwritten. Commit or stash them first. Nothing was changed.", true),
        (["Could not resolve host", "Could not connect", "Connection timed out", "Connection refused", "Failed to connect", "unable to access"],
            "the remote could not be reached. Check your network connection and the remote URL.", false),
        (["does not appear to be a git repository", "Repository not found"],
            "the remote repository was not found, or you do not have access to it.", false),
        (["pre-push hook"],
            "the push was rejected by your pre-push hook. See the details.", false),
        // The server said no (a protected branch, a server-side hook): its reason is in the details. Nothing changed there.
        (["remote rejected", "hook declined"],
            "the remote refused it. Nothing was changed; the server's reason is in the details.", true)
    ];

    public static GitCommandException For(string operation, GitCommandResult result)
    {
        result = result with { StandardError = ProgressFreeText.Strip(result.StandardError) };
        var text = result.StandardError + "\n" + result.StandardOutput;

        // Checked first: a fetch that could not update a ref because of a lock also prints "unable to update local ref".
        if (LockLine().Match(text) is { Success: true } locked)
        {
            var path = locked.Groups["path"].Value;
            return new GitCommandException(
                $"{operation} failed: Git found a lock file ({Shown(path)}). Another Git program may be running, or it was left behind.",
                result) { LockPath = path };
        }

        foreach (var (markers, advice, refusal) in Known)
        {
            if (markers.Any(marker => text.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                return refusal
                    ? new GitCommandException($"{operation} was refused: {advice}", result, isRefusal: true) { IsStaleLease = markers[0] == StaleInfo }
                    : new GitCommandException($"{operation} failed: {advice}", result);
            }
        }

        return new GitCommandException($"{operation} failed.", result);
    }

    // ".git/refs/remotes/origin/main.lock" rather than the whole absolute path; a path outside a .git folder stays whole.
    private static string Shown(string path)
    {
        var start = path.Replace('\\', '/').LastIndexOf("/.git/", StringComparison.Ordinal);
        return start < 0 ? path : path[(start + 1)..];
    }

    // Git's lockfile error: "Unable to create 'C:/repo/.git/refs/remotes/origin/main.lock': File exists."
    [GeneratedRegex(@"Unable to create '(?<path>[^'\r\n]+\.lock)': File exists", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex LockLine();
}
