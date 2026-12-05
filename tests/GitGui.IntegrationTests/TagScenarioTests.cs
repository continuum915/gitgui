using GitGui.Application.Tags;
using GitGui.Application.Remote;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>The sidebar's tags against real Git: newest first, annotated or not, and tags brought in by Fetch.</summary>
public sealed class TagScenarioTests
{
    [Fact]
    public async Task Tags_list_newest_first_with_annotated_marked()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("-c", "user.name=T", "-c", "user.email=t@example.com", "tag", "v1.0");
        var first = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        repo.Write("f.txt", "two\n");
        await repo.GitAsync("add", "f.txt");
        await repo.GitAsync("commit", "-q", "-m", "second");
        await repo.GitAsync("-c", "user.name=T", "-c", "user.email=t@example.com", "tag", "-a", "v2.0", "-m", "Release 2");
        var second = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var result = await stack.Tags.LoadAsync(stack.Tags.CurrentScope!);

        Assert.Equal(TagReadStatus.Loaded, result.Status);
        var tags = result.Tags!.ToDictionary(tag => tag.Name);
        Assert.Equal((first, false), (tags["v1.0"].CommitId, tags["v1.0"].IsAnnotated));
        Assert.Equal((second, true), (tags["v2.0"].CommitId, tags["v2.0"].IsAnnotated));
        Assert.True(result.Tags!.Select(tag => tag.Date).SequenceEqual(result.Tags!.Select(tag => tag.Date).OrderByDescending(date => date)));
    }

    [Fact]
    public async Task A_tag_brought_in_by_fetch_is_listed()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        using var other = await TempRepo.CloneAsync(origin);
        await other.GitAsync("tag", "from-origin");
        await other.GitAsync("push", "-q", "origin", "refs/tags/from-origin");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        Assert.Empty((await stack.Tags.LoadAsync(stack.Tags.CurrentScope!)).Tags!);

        var current = stack.Sessions.Current!;
        var fetched = await stack.Fetch.FetchAsync(new RemoteActionRequest(current.Session.Id, current.Revision));

        Assert.True(fetched.IsSuccess, fetched.Message);
        var tag = Assert.Single((await stack.Tags.LoadAsync(stack.Tags.CurrentScope!)).Tags!);
        Assert.Equal("from-origin", tag.Name);
    }

    [Fact]
    public async Task Creating_makes_lightweight_and_annotated_tags_on_the_commit()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var light = await CreateAsync(stack, "v1.0", null, head);
        var annotated = await CreateAsync(stack, "v1.1", "Release 1.1\n\nNotes", head);

        Assert.True(light.IsSuccess, light.Message);
        Assert.True(annotated.IsSuccess, annotated.Message);
        Assert.Equal("commit", (await repo.GitAsync("cat-file", "-t", "refs/tags/v1.0")).Trim());
        Assert.Equal("tag", (await repo.GitAsync("cat-file", "-t", "refs/tags/v1.1")).Trim());
        Assert.Equal(head, (await repo.GitAsync("rev-parse", "v1.1^{commit}")).Trim());
        Assert.Contains("Release 1.1", await repo.GitAsync("tag", "-l", "-n1", "v1.1"));
    }

    [Theory]
    [InlineData("v1.0", "already exists")]
    [InlineData("bad name", "is not a valid tag name")]
    [InlineData("-x", "is not a valid tag name")]
    [InlineData("a..b", "is not a valid tag name")]
    public async Task A_taken_or_invalid_name_is_refused_and_nothing_is_created(string name, string reason)
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("tag", "v1.0");
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await CreateAsync(stack, name, null, head);

        Assert.False(outcome.IsSuccess);
        Assert.Contains(reason, outcome.Message);
        Assert.Equal("v1.0", (await repo.GitAsync("tag", "-l")).Trim());
    }

    private static Task<GitGui.Application.Operations.OperationOutcome> CreateAsync(RealStack stack, string name, string? message, string commitId)
    {
        var current = stack.Sessions.Current!;
        return stack.Tags.CreateAsync(new TagCreateRequest(current.Session.Id, current.Revision, name, message, commitId));
    }

    [Fact]
    public async Task Pushing_one_tag_sends_only_that_tag_and_push_all_sends_the_rest()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("tag", "v1.0");
        await local.GitAsync("tag", "v1.1");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        var one = await PushAsync(stack, "v1.0");

        Assert.True(one.IsSuccess, one.Message);
        Assert.Equal("Pushed v1.0 to origin.", one.Message);
        Assert.Equal("v1.0", (await origin.GitAsync("tag", "-l")).Trim());

        var all = await PushAsync(stack, null);

        Assert.True(all.IsSuccess, all.Message);
        Assert.Equal(["v1.0", "v1.1"], (await origin.GitAsync("tag", "-l")).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    [Fact]
    public async Task A_tag_created_then_pushed_arrives_on_origin()
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        var head = (await local.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);

        Assert.True((await CreateAsync(stack, "release", "Release", head)).IsSuccess);
        var pushed = await PushAsync(stack, "release");

        Assert.True(pushed.IsSuccess, pushed.Message);
        Assert.Equal(head, (await origin.GitAsync("rev-parse", "release^{commit}")).Trim());
    }

    [Fact]
    public async Task Pushing_without_a_remote_is_refused()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("tag", "v1.0");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var outcome = await PushAsync(stack, "v1.0");

        Assert.False(outcome.IsSuccess);
        Assert.StartsWith("This repository has no remote.", outcome.Message);
    }

    private static Task<GitGui.Application.Operations.OperationOutcome> PushAsync(RealStack stack, string? name)
    {
        var current = stack.Sessions.Current!;
        return stack.Tags.PushAsync(new TagPushRequest(current.Session.Id, current.Revision, name));
    }

    [Theory]
    [InlineData(true, false, "Deleted v1.0 here.", false, true)]
    [InlineData(false, true, "Deleted v1.0 on origin. It is still here.", true, false)]
    [InlineData(true, true, "Deleted v1.0 here and on origin.", false, false)]
    public async Task Deleting_here_on_origin_or_both_removes_exactly_those(bool here, bool onOrigin, string message, bool keptHere, bool keptOnOrigin)
    {
        var (local, origin) = await TempRepo.CreateWithOriginAsync();
        using var _1 = local;
        using var _2 = origin;
        await local.GitAsync("tag", "v1.0");
        await local.GitAsync("push", "-q", "origin", "refs/tags/v1.0");
        var stack = new RealStack();
        await stack.OpenAsync(local.Root);
        var check = await stack.Tags.CheckRemoteAsync("v1.0");
        Assert.Equal(("origin", (bool?)true), (check.Remote, check.HasTag));

        var current = stack.Sessions.Current!;
        var outcome = await stack.Tags.DeleteAsync(new TagDeleteRequest(current.Session.Id, current.Revision, "v1.0", here, onOrigin ? "origin" : null));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(message, outcome.Message);
        Assert.Equal(keptHere, (await local.GitAsync("tag", "-l", "v1.0")).Trim() == "v1.0");
        Assert.Equal(keptOnOrigin, (await origin.GitAsync("tag", "-l", "v1.0")).Trim() == "v1.0");
    }

    [Fact]
    public async Task Checking_out_a_tag_detaches_head_at_its_commit()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        var tagged = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        await repo.GitAsync("tag", "-a", "v1.0", "-m", "One");
        repo.Write("next.txt", "next\n");
        await repo.GitAsync("add", "next.txt");
        await repo.GitAsync("commit", "-q", "-m", "next");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var current = stack.Sessions.Current!;
        var outcome = await stack.Tags.CheckOutDetachedAsync(new TagCheckOutRequest(current.Session.Id, current.Revision, "v1.0"));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal(tagged, (await repo.GitAsync("rev-parse", "HEAD")).Trim());
        Assert.True(stack.Sessions.Current!.Status.Branch.IsDetached);
    }

    [Fact]
    public async Task A_local_change_the_checkout_would_overwrite_is_refused_and_kept()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        repo.Write("f.txt", "one\n");
        await repo.GitAsync("add", "f.txt");
        await repo.GitAsync("commit", "-q", "-m", "one");
        await repo.GitAsync("tag", "v1.0");
        repo.Write("f.txt", "two\n");
        await repo.GitAsync("commit", "-q", "-am", "two");
        repo.Write("f.txt", "mine\n");
        var head = (await repo.GitAsync("rev-parse", "HEAD")).Trim();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var current = stack.Sessions.Current!;
        var outcome = await stack.Tags.CheckOutDetachedAsync(new TagCheckOutRequest(current.Session.Id, current.Revision, "v1.0"));

        Assert.False(outcome.IsSuccess);
        Assert.Contains("Git refused to check out v1.0", outcome.Message);
        Assert.Equal(head, (await repo.GitAsync("rev-parse", "HEAD")).Trim());
        Assert.Equal("mine\n", repo.Read("f.txt"));
    }

    [Fact]
    public async Task A_remote_that_cannot_be_reached_is_reported_without_throwing()
    {
        using var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        await repo.GitAsync("remote", "add", "origin", Path.Combine(Path.GetTempPath(), $"gitgui-missing-{Guid.NewGuid():N}"));
        await repo.GitAsync("tag", "v1.0");
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);

        var check = await stack.Tags.CheckRemoteAsync("v1.0");

        Assert.Null(check.HasTag);
        Assert.StartsWith("Couldn't ask the remote", check.Problem);
    }
}
