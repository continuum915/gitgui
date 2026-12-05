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
}
