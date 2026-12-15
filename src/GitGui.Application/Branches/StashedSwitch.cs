using GitGui.Application.Abstractions;
using GitGui.Application.Operations;
using GitGui.Application.Sessions;
using GitGui.Domain.Git;

namespace GitGui.Application.Branches;

/// <summary>
/// A switch with local changes in the way: finds the blocking changes, and runs the switch with them stashed first when the
/// user asked (<see cref="SwitchStash"/>). Nothing is lost: a stash is dropped only after it re-applied cleanly, and a switch
/// that fails after the stash puts the changes back on the branch they came from.
/// </summary>
public sealed class StashedSwitch
{
    private readonly IGitBranchService _reader;
    private readonly IGitStashChangeService _stash;

    public StashedSwitch(IGitBranchService reader, IGitStashChangeService stash)
    {
        _reader = reader;
        _stash = stash;
    }

    /// <summary>
    /// The changed files that also differ on <paramref name="target"/> (a full ref or a commit id), so Git would refuse to
    /// switch over them. Empty when the working tree is clean or HEAD is unborn.
    /// </summary>
    public async Task<IReadOnlyList<GitFileStatus>> BlockersAsync(RepositorySnapshot snapshot, string target, CancellationToken token = default)
    {
        var status = snapshot.Status;
        if (status.Files.Count == 0 || status.Branch.IsUnborn)
        {
            return [];
        }

        var differing = await _reader.DifferingPathsAsync(snapshot.Session.Root, target, snapshot.Session.Executable, token);
        return SwitchBlockers.Find(status.Files, differing);
    }

    /// <summary>Why the changes can't be stashed (conflicted files), or null.</summary>
    public static string? Refusal(SwitchStashChoice stash, RepositorySnapshot snapshot) =>
        stash.Stashes && snapshot.Status.Files.Any(file => file.IsUnmerged)
            ? "Resolve the conflicted files first; Git can't stash them. Nothing was changed."
            : null;

    /// <summary>What a cancel may have left: the stash is the place to look.</summary>
    public static Interruption Interrupted(string target) =>
        new($"Switching was cancelled. If your changes are missing, they're in the stash list as '{SwitchBlockers.StashMessage(target)}'.");

    /// <summary>
    /// Runs <paramref name="doSwitch"/>, stashing first unless <paramref name="stash"/> says not to or there is nothing to
    /// stash (untracked files count only when they go into the stash). Returns the toast: <paramref name="switched"/> ("Switched to topic") and what happened to
    /// the changes.
    /// </summary>
    public async Task<string> RunAsync(SwitchStashChoice stash, string target, RepositorySnapshot before, Func<CancellationToken, Task> doSwitch, string switched, CancellationToken token)
    {
        if (!stash.Stashes || !before.Status.Files.Any(file => stash.IncludeUntracked || !file.IsUntracked))
        {
            await doSwitch(token);
            return switched + BranchRefusals.ChangesCame(before);
        }

        var session = before.Session;
        var message = SwitchBlockers.StashMessage(target);
        await _stash.PushAsync(session.Root, message, stash.IncludeUntracked, session.Executable, token);
        try
        {
            await doSwitch(token);
        }
        catch (GitCommandException refused)
        {
            throw await PutBackAsync(refused, message, session, token);
        }

        return stash.Mode == SwitchStash.Keep
            ? $"{switched} · your changes are in the stash list ({message})"
            : await ReapplyAsync(switched, message, session, token);
    }

    private async Task<string> ReapplyAsync(string switched, string message, RepositorySession session, CancellationToken token)
    {
        GitStashReapply reapplied;
        try
        {
            reapplied = await _stash.ReapplyAsync(session.Root, drop: true, session.Executable, token);
        }
        catch (GitCommandException)
        {
            // The switch happened, so this is still a success; the stash is untouched.
            return $"{switched}, but your changes could not be re-applied. They're in the stash list as '{message}'.";
        }

        return reapplied switch
        {
            { Result: GitStashApplyResult.Conflicts } => $"{switched}, but re-applying your changes conflicted. Resolve the files in Changes; the stash is kept until you drop it.",
            { IndexKept: false } => $"{switched} · your changes were stashed and re-applied (unstaged)",
            _ => $"{switched} · your changes were stashed and re-applied"
        };
    }

    // HEAD did not move, so popping the stash onto the same commit restores the changes as they were.
    private async Task<GitCommandException> PutBackAsync(GitCommandException refused, string message, RepositorySession session, CancellationToken token)
    {
        var where = $" Your changes are in the stash list as '{message}'.";
        try
        {
            var back = await _stash.ReapplyAsync(session.Root, drop: true, session.Executable, token);
            if (back.Result == GitStashApplyResult.Clean)
            {
                where = " Your changes were stashed and put back.";
            }
        }
        catch (GitCommandException)
        {
            // Keep the stash-list hint.
        }

        return new GitCommandException(refused.Message + where, new GitCommandResult(refused.ExitCode, string.Empty, refused.Details), refused.IsRefusal);
    }
}
