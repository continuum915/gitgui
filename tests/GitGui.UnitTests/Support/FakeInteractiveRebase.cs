using GitGui.Application.Abstractions;
using GitGui.Domain.Git;

namespace GitGui.UnitTests.Support;

/// <summary>Scripted interactive rebase ranges, previews and runs. Its own class, like <see cref="FakeRebase"/>.</summary>
internal sealed class FakeInteractiveRebase : IGitInteractiveRebaseService
{
    /// <summary>What a read without a start returns.</summary>
    public RebaseRange Default { get; set; } = Range("start", "add a", "add b", "add c", "add d");

    /// <summary>Ranges by start id; a start without one is refused as the real service refuses it.</summary>
    public Dictionary<string, RebaseRange> Ranges { get; } = new();

    public RebasePlanPreview Preview { get; set; } = new(null, null);

    public List<RebasePlan> PreviewCalls { get; } = new();

    public List<(RebasePlan Plan, bool AutoStash)> RunCalls { get; } = new();

    public RebaseResult Result { get; set; } = new(RebaseOutcome.Replayed, 4, 4, []);

    public Exception? Failure { get; set; }

    /// <summary>
    /// A range after <paramref name="start"/> with one commit per subject, oldest first; ids are the subject's last word
    /// repeated ("add a" → "aaaaaaaa…"), and the starts list is the newest commit's parents back to <paramref name="start"/>.
    /// </summary>
    public static RebaseRange Range(string start, params string[] subjects)
    {
        var now = new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
        var commits = subjects.Select((subject, i) => Commit(subject, now.AddHours(i - subjects.Length))).ToList();
        var starts = commits.Take(commits.Count - 1).Reverse().Append(Commit(start, now.AddDays(-1), start)).ToList();
        return new RebaseRange("head", start, commits, starts) { Limit = RebaseRangeLimit.Root, LimitId = start };
    }

    public static string Id(string subject) => new(subject[^1], 40);

    public static RebaseRangeCommit Commit(string subject, DateTimeOffset date, string? id = null) =>
        new(id ?? Id(subject), subject, subject + "\n\nbody of " + subject, "Ada", date);

    public Task<RebaseRange> RangeAsync(string repositoryPath, string? startId, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        ThrowIfFailing();
        if (startId is null)
        {
            return Task.FromResult(Default);
        }

        return Ranges.TryGetValue(startId, out var range)
            ? Task.FromResult(range)
            : throw new GitCommandException("That commit isn't on the part of this branch that can be edited.", new GitCommandResult(1, string.Empty, string.Empty), isRefusal: true);
    }

    public Task<RebasePlanPreview> PreviewAsync(string repositoryPath, RebasePlan plan, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        PreviewCalls.Add(plan);
        return Task.FromResult(Preview);
    }

    public Task<RebaseResult> RunAsync(string repositoryPath, RebasePlan plan, bool autoStash, GitExecutableInfo executable, CancellationToken cancellationToken = default)
    {
        RunCalls.Add((plan, autoStash));
        ThrowIfFailing();
        return Task.FromResult(Result);
    }

    private void ThrowIfFailing()
    {
        if (Failure is { } failure)
        {
            throw failure;
        }
    }
}
