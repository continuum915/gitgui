using GitGui.Application.Commit;
using GitGui.Application.Sessions;
using GitGui.Domain.App;
using GitGui.Domain.Git;

namespace GitGui.App.ViewModels;

/// <summary>
/// Puts the message Git prepared for a merge or squash (MERGE_MSG / SQUASH_MSG) into an empty composer, once per message
///. A message the user cleared is not put back; when the merge ends without being
/// committed (an abort) the composer forgets it.
/// </summary>
public sealed class MergeMessagePrefill
{
    private readonly ICommitWorkflow _workflow;
    private int _triedRevision = -1;

    public MergeMessagePrefill(ICommitWorkflow workflow)
    {
        _workflow = workflow;
    }

    /// <summary>The text last put in the composer, or null.</summary>
    public CommitDraft? Prefilled { get; private set; }

    /// <summary>A merge was in progress before and is not now (committed or aborted).</summary>
    public static bool Ended(RepositorySnapshot? before, RepositorySnapshot? now) =>
        before?.Status.InProgressOperation == GitOperationKind.Merge && now?.Status.InProgressOperation != GitOperationKind.Merge;

    public void Forget() => Prefilled = null;

    /// <summary>
    /// The message to show, or null: only for an empty composer that is not amending, during a merge or while something is
    /// staged (a squash), at most one read per snapshot revision.
    /// </summary>
    public async Task<CommitDraft?> NextAsync(RepositorySnapshot snapshot, bool composerEmpty, bool amending)
    {
        var status = snapshot.Status;
        var candidate = status.InProgressOperation == GitOperationKind.Merge
            || (status.InProgressOperation == GitOperationKind.None && status.Files.Any(file => file.HasStagedChange));
        if (!composerEmpty || amending || !candidate || snapshot.Revision == _triedRevision)
        {
            return null;
        }

        _triedRevision = snapshot.Revision;
        var message = await ReadAsync(snapshot);
        if (message is null || Split(message) == Prefilled)
        {
            return null;
        }

        Prefilled = Split(message);
        return Prefilled;
    }

    /// <summary>The first line is the summary; the rest, trimmed, is the description.</summary>
    public static CommitDraft Split(string message)
    {
        var text = message.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        var cut = text.IndexOf('\n');
        return cut < 0 ? new CommitDraft(text, string.Empty) : new CommitDraft(text[..cut].Trim(), text[(cut + 1)..].Trim());
    }

    // The prefill is a convenience: a failed read leaves the composer as it is.
    private async Task<string?> ReadAsync(RepositorySnapshot snapshot)
    {
        try
        {
            return await _workflow.LoadMergeMessageAsync(snapshot);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
