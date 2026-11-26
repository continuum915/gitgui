using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests.Support;

/// <summary>
/// Canned data modelled on the design mockup's ledger-service repository, so snapshots look like the design.
/// </summary>
internal static class SampleRepository
{
    public const string Root = @"C:\src\ledger-service.limits";
    public const string Other = @"C:\src\ledger-web";
    public const string Branch = "feature/transfer-limits";

    /// <summary>A branch a teammate pushed that has no local branch yet.</summary>
    public const string RemoteOnly = "feature/fx-rates";
    public const int StagedCount = 4;
    public const int WorkingCount = 3;
    public const int CommitCount = 7;

    public static void Arrange(FakeGit git)
    {
        git.AddRepository(Root, Status());
        git.State = new AppState(Root, [Root, Other]);
        git.DiffContent = new GitDiffContent(GitDiffKind.Text, Diff);
        git.Branches.AddRange(Branches());
        git.Worktrees.Arrange(@"C:\src\ledger-service", "main",
            FakeWorktrees.Make(Root, Branch),
            FakeWorktrees.Make(@"C:\src\ledger-service.rounding", "fix/rounding"));
        git.Log.AddRange(Commits());
        var first = git.Log[0];
        git.Details[first.Id] = new GitCommitDetails(first, "Adds the policy interface and wires it into AccountService.\nRefs LED-418.",
        [
            new GitCommitFile("src/Ledger/Accounts/AccountService.cs", null, GitFileState.Modified) { Added = 9, Deleted = 2 },
            new GitCommitFile("src/Ledger/Accounts/TransferLimitPolicy.cs", null, GitFileState.Added) { Added = 16, Deleted = 0 },
            new GitCommitFile("tests/Ledger.Tests/TransferTests.cs", null, GitFileState.Modified) { Added = 12, Deleted = 0 },
        ]);
    }

    public static GitRepositoryStatus Status() => new(
        new GitRepositoryBranchStatus(Branch, "origin/" + Branch, 1, 0) { HeadId = "3f2a91c0d1e2f3a4b5c6d7e8f9a0b1c2d3e4f5a6" },
        [
            new("src/Ledger/Accounts/AccountService.cs", null, GitFileState.Modified, GitFileState.Modified, false),
            new("src/Ledger/Accounts/TransferLimitPolicy.cs", null, GitFileState.Added, GitFileState.Unmodified, false),
            new("tests/Ledger.Tests/TransferTests.cs", null, GitFileState.Modified, GitFileState.Unmodified, false),
            new("src/Ledger/appsettings.Development.json", null, GitFileState.Unmodified, GitFileState.Modified, false),
            new("docs/transfer-limits.md", "docs/limits.md", GitFileState.Renamed, GitFileState.Unmodified, false),
            new("src/Ledger/Import/LegacyCsvImporter.cs", null, GitFileState.Unmodified, GitFileState.Deleted, false),
        ],
        false);

    private static IEnumerable<GitBranch> Branches() =>
    [
        new(Branch, "refs/heads/" + Branch, "3f2a91c0d1e2") { IsCurrent = true, Upstream = "origin/" + Branch, Ahead = 1, TipSubject = "Validate daily transfer limit per account" },
        new("main", "refs/heads/main", "b81d07e0d1e2") { Upstream = "origin/main", TipSubject = "Bump Npgsql to 8.0.4", WorktreePath = @"C:\src\ledger-service" },
        new("fix/rounding", "refs/heads/fix/rounding", "c04e1f90d1e2") { TipSubject = "Round currency using banker's rounding", WorktreePath = @"C:\src\ledger-service.rounding" },
        new("spike/audit-trail", "refs/heads/spike/audit-trail", "0d3c5e80d1e2") { TipSubject = "Spike: audit trail" },
        new("origin/main", "refs/remotes/origin/main", "b81d07e0d1e2") { IsRemote = true, Remote = "origin", TipSubject = "Bump Npgsql to 8.0.4" },
        new("origin/" + Branch, "refs/remotes/origin/" + Branch, "91ac4d20d1e2") { IsRemote = true, Remote = "origin", TipSubject = "Introduce TransferLimitPolicy options" },
        new("origin/" + RemoteOnly, "refs/remotes/origin/" + RemoteOnly, "7b19e2a0d1e2") { IsRemote = true, Remote = "origin", TipSubject = "Show FX rates on transfers" },
    ];

    private static GitCommitRef Local(string name, bool head = false) => new(name, GitRefKind.LocalBranch, head);

    private static GitCommitRef Remote(string name) => new(name, GitRefKind.RemoteBranch);

    private static IEnumerable<GitCommitSummary> Commits()
    {
        var now = DateTimeOffset.Now; // ages then read like the design: 2h, 5h, 1d…
        GitCommitSummary C(string id, string subject, string author, double hoursAgo, params string[] parents) =>
            new(id.PadRight(40, '0'), subject, author, now.AddHours(-hoursAgo), parents.Select(p => p.PadRight(40, '0')).ToArray());
        return
        [
            C("3f2a91c", "Validate daily transfer limit per account", "Mara Okafor", 2, "91ac4d2") with { Refs = [Local(Branch, head: true)] },
            C("91ac4d2", "Introduce TransferLimitPolicy options", "Mara Okafor", 24, "5e7720b") with { Refs = [Remote("origin/" + Branch)] },
            C("b81d07e", "Bump Npgsql to 8.0.4", "renovate[bot]", 5, "5e7720b") with { Refs = [Local("main"), Remote("origin/main")] },
            C("5e7720b", "Merge pull request #212 from fix/rounding", "Jonas Weber", 26, "a77b210", "c04e1f9"),
            C("c04e1f9", "Round currency using banker's rounding", "Jonas Weber", 48, "a77b210") with { Refs = [Local("fix/rounding")] },
            C("a77b210", "Release 2.4.0", "Jonas Weber", 72, "0d3c5e8") with { Refs = [new GitCommitRef("v2.4.0", GitRefKind.Tag)] },
            C("0d3c5e8", "Statement importer handles BOM", "Priya Natarajan", 96),
        ];
    }

    private const string Diff = """
        diff --git a/src/Ledger/Accounts/AccountService.cs b/src/Ledger/Accounts/AccountService.cs
        --- a/src/Ledger/Accounts/AccountService.cs
        +++ b/src/Ledger/Accounts/AccountService.cs
        @@ -38,9 +38,17 @@ public sealed class AccountService
             public async Task<Result<Transfer>> TransferAsync(TransferRequest request, CancellationToken ct)
             {
        -        var source = await _accounts.GetAsync(request.SourceId, ct);
        -        var target = await _accounts.GetAsync(request.TargetId, ct);
        +        var source = await _accounts.GetAsync(request.SourceId, ct)
        +            ?? throw new AccountNotFoundException(request.SourceId);
        +        var target = await _accounts.GetAsync(request.TargetId, ct)
        +            ?? throw new AccountNotFoundException(request.TargetId);
        +
        +        // Daily limits are evaluated before we open the transaction.
        +        var limit = await _limits.EvaluateAsync(source, request.Amount, ct);
        +        if (!limit.Allowed)
        +            return Result.Fail<Transfer>(limit.Reason);

                 using var tx = await _db.BeginTransactionAsync(ct);
                 source.Debit(request.Amount);
                 target.Credit(request.Amount);

        """;
}
