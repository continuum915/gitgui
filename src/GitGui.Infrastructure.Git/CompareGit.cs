using System.Text;
using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.Infrastructure.Git;

/// <summary>Small reads Compare shares between its snapshot and its service.</summary>
internal static class CompareGit
{
    public static readonly string[] Quiet = ["-c", "core.quotepath=off", "-c", "color.ui=never"];

    /// <summary>The empty tree's id in this repository's hash (SHA-1 or SHA-256), for a side on an unborn branch.</summary>
    public static async Task<string> EmptyTreeAsync(IGitProcessRunner runner, string root, GitExecutableInfo executable, CancellationToken token)
    {
        var result = await runner.RunBytesAsync(executable.ExecutablePath, root, ["hash-object", "-t", "tree", "--stdin"], [], token);
        result.EnsureSuccess("Git could not name the empty tree.");
        return Encoding.ASCII.GetString(result.Output).Trim();
    }
}
