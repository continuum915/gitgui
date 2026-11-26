using GitGui.Application.Operations;
using GitGui.Application.Remote;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>Fast-forward-only pull through the real stack against a local bare remote.</summary>
public sealed class PullScenarioTests
{
    private static async Task<OperationOutcome> PullAsync(RealStack stack)
    {
        var current = stack.Sessions.Current!;
        return await stack.Pull.PullAsync(new RemoteActionRequest(current.Session.Id, current.Revision));
    }

    private static async Task PushFromOtherAsync(TempRepo origin, string file, string content)
    {
        using var other = await TempRepo.CloneAsync(origin);
        other.Write(file, content);
        await other.GitAsync("add", ".");
        await other.GitAsync("commit", "-q", "-m", $"change {file}");
        await other.GitAsync("push", "-q");
    }

    [Fact]
    public async Task Pull_fast_forwards_and_keeps_unrelated_uncommitted_work()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await PushFromOtherAsync(origin, "theirs.txt", "from someone else\n");
        local.Write("mine.txt", "uncommitted\n");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PullAsync(stack);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Contains("(fast-forward)", outcome.Message);
        Assert.Equal("from someone else\n", local.Read("theirs.txt"));
        Assert.Equal("uncommitted\n", local.Read("mine.txt"));
        Assert.Equal(0, stack.Sessions.Current!.Status.Branch.BehindBy);
    }

    [Fact]
    public async Task Pull_when_already_up_to_date_changes_nothing()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        var head = (await local.GitAsync("rev-parse", "HEAD")).Trim();

        var outcome = await PullAsync(stack);

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("main is up to date with origin", outcome.Message);
        Assert.Equal(head, (await local.GitAsync("rev-parse", "HEAD")).Trim());
    }

    [Fact]
    public async Task Diverged_history_is_refused_even_when_git_is_configured_to_rebase_on_pull()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("config", "pull.rebase", "true");
        await PushFromOtherAsync(origin, "theirs.txt", "theirs\n");
        local.Write("mine.txt", "mine\n");
        await local.GitAsync("add", ".");
        await local.GitAsync("commit", "-q", "-m", "my change");
        var head = (await local.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PullAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("diverged", outcome.Message);
        Assert.Equal(head, (await local.GitAsync("rev-parse", "HEAD")).Trim());
        Assert.False(local.Exists("theirs.txt"));
        Assert.Equal(string.Empty, (await local.GitAsync("status", "--porcelain")).Trim());
        Assert.False(Directory.Exists(Path.Combine(local.Root, ".git", "rebase-merge")));
    }

    [Fact]
    public async Task Pull_that_would_overwrite_local_edits_is_refused_and_leaves_them_intact()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await PushFromOtherAsync(origin, "README.md", "# changed upstream\n");
        local.Write("README.md", "# my local edit\n");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var outcome = await PullAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("overwritten", outcome.Message);
        Assert.Equal("# my local edit\n", local.Read("README.md"));
    }

    [Fact]
    public async Task Pull_without_an_upstream_is_rejected_with_guidance()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await PullAsync(stack);

        Assert.Equal(OperationStatus.Rejected, outcome.Status);
        Assert.Contains("no upstream", outcome.Message);
    }

    [Fact]
    public async Task Pull_reports_its_fetch_and_then_updating_your_files()
    {
        // Git shows "Updating files" only after 2 s (a delayed progress); a small test checkout needs no delay. Process-wide,
        // and harmless elsewhere: Git prints progress only when asked with --progress.
        Environment.SetEnvironmentVariable("GIT_PROGRESS_DELAY", "0");
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using (var other = await TempRepo.CloneAsync(origin))
        {
            await RemoteProgress.CommitRandomFilesAsync(other);
            await other.GitAsync("push", "-q");
        }

        var progress = new ProgressRecorder();

        var moved = await RemoteProgress.Service.PullFastForwardAsync(local.Root, progress, local.Executable);

        Assert.True(moved);
        var receiving = progress.Last(report => report is { Phase: "Receiving objects" });
        var updating = progress.First(report => report.ChangesFiles);
        Assert.True(receiving >= 0 && receiving < updating, string.Join(" | ", progress.Reports));
        Assert.Contains(progress.Reports, report => report is { Phase: "Updating your files", ChangesFiles: true, Remote: false, Percent: 100, Total: 120 });
        Assert.Contains(progress.Reports, report => report is { Remote: true, RemoteName: "origin" });
    }

    // Git's own "Updating files" can come 2 s late or never, so the
    // service announces the step as the fast-forward starts; nothing is announced when there is nothing to write.
    [Fact]
    public async Task Pull_announces_updating_your_files_as_the_fast_forward_starts_and_not_when_up_to_date()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await PushFromOtherAsync(origin, "theirs.txt", "theirs\n");
        var progress = new ProgressRecorder();

        Assert.True(await RemoteProgress.Service.PullFastForwardAsync(local.Root, progress, local.Executable));

        var announced = progress.First(report => report.ChangesFiles);
        Assert.True(announced >= 0, string.Join(" | ", progress.Reports));
        Assert.Equal(new GitGui.Domain.Git.GitProgress("Updating your files", null) { ChangesFiles = true }, progress.Reports[announced]);

        var again = new ProgressRecorder();
        Assert.False(await RemoteProgress.Service.PullFastForwardAsync(local.Root, again, local.Executable));
        Assert.DoesNotContain(again.Reports, report => report.ChangesFiles);
    }
}
