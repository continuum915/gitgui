using GitGui.Application.Operations;

namespace GitGui.Application.Remote;

/// <summary>
/// What a cancelled fetch, pull or push did, worded from the progress Git had reported.
/// Each is asked only after Git and everything it started has exited.
/// </summary>
public static class RemoteCancels
{
    /// <summary>Recovery guidance for a pull stopped while Git rewrote the working tree (the toast's Details).</summary>
    public const string PullRecovery =
        "Git was stopped while it wrote the new versions of your files. Your branch still points to its old commit, " +
        "some new files are present as untracked files, and Git may have left its index lock behind.\n\n" +
        "To finish the pull:\n" +
        "1. Close other Git programs. If Git reports that .git/index.lock exists, delete that file.\n" +
        "2. Pull again. Git lists the untracked files it would overwrite; they are the new versions it had written. " +
        "Move or delete those files (keep a copy of any you made yourself), then pull again.";

    /// <summary>A fetch changes only remote-tracking branches, and Git updates them only after everything arrived.</summary>
    public static Interruption Fetch() => new(
        "Fetch was cancelled. Your branches and files are unchanged; remote branches not yet updated will be on the next fetch.",
        SuggestsFetch: true);

    /// <summary>Pull fetches first and only then rewrites files; <paramref name="tracker"/> says which step it reached.</summary>
    public static Interruption Pull(RemoteProgressTracker tracker) =>
        tracker.Last is { ChangesFiles: true }
            ? new("Pull was stopped while updating your files. Some files were written; see Details for how to finish.", PullRecovery)
            : new("Pull was cancelled before it changed your files.");

    /// <summary>
    /// The server updates a branch only after it has received everything, so before "Writing objects 100%" nothing changed
    /// on the remote; after it the remote may have moved while the remote-tracking branch here did not.
    /// </summary>
    /// <param name="operation">"Push", "Force push" or "Force push with lease".</param>
    /// <param name="remote">The remote's name, or null when the push had not resolved one yet.</param>
    public static Interruption Push(string operation, string? remote, RemoteProgressTracker tracker) =>
        tracker.Log.SentEverything
            ? new($"{operation} was cancelled after sending everything. It may already be on {remote ?? "the remote"}; Fetch to check.", SuggestsFetch: true)
            : new($"{operation} was cancelled. Nothing changed on {remote ?? "the remote"}.");

    /// <summary>
    /// A delete sends no objects, so no report tells whether the server had already removed the branch when Git was stopped
    /// (its hooks may still have been running); only a fetch settles it.
    /// </summary>
    public static Interruption DeleteOnRemote(string remote, string name) =>
        new($"Delete on {remote} was cancelled. {remote} may or may not have deleted {name} yet; Fetch to check.", SuggestsFetch: true);
}
