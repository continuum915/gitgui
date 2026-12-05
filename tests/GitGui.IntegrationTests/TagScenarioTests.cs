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
}
