using GitGui.Application.Changes;
using GitGui.Domain.Git;
using GitGui.IntegrationTests.Support;

namespace GitGui.IntegrationTests;

/// <summary>The editor's workflow over the real stack, from a stopped merge to a commit.</summary>
public sealed class ConflictEditorScenarioTests : IDisposable
{
    private readonly List<TempRepo> _repos = [];

    public void Dispose() => _repos.ForEach(repo => repo.Dispose());

    private async Task<TempRepo> MergedAsync()
    {
        var repo = await TempRepo.CreateAsync(withInitialCommit: true);
        _repos.Add(repo);
        repo.Write("f.txt", "a\nb\nc\nd\ne\n");
        await repo.GitAsync("add", "f.txt");
        await repo.GitAsync("commit", "-q", "-m", "base");
        await repo.GitAsync("switch", "-q", "-c", "feature");
        repo.Write("f.txt", "a\nB-feat\nc\nd\nE-feat\n");
        await repo.GitAsync("commit", "-q", "-am", "feature");
        await repo.GitAsync("switch", "-q", "main");
        repo.Write("f.txt", "a\nB-main\nc\nd\nE-main\n");
        await repo.GitAsync("commit", "-q", "-am", "main");
        await repo.TryGitAsync("merge", "feature");
        return repo;
    }

    [Fact]
    public async Task Save_then_mark_resolved_writes_the_file_and_stages_it()
    {
        var repo = await MergedAsync();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var file = (await stack.ConflictEditor.ReadAsync("f.txt"))!;
        Assert.Equal(ConflictFileKind.Text, file.Kind);

        var snapshot = stack.Sessions.Current!;
        var partial = ConflictMerge.BuildPartial(file.Document!, ["B-main", null], new ConflictMarkerLabels("CURRENT main", "BASE", "INCOMING feature"), file.Working.LineEnding);
        var saved = await stack.ConflictEditor.WriteAsync(new ConflictWriteRequest(snapshot.Session.Id, snapshot.Revision, "f.txt", partial, file.Working));
        Assert.True(saved.Outcome.IsSuccess, saved.Outcome.Message);
        Assert.Contains("<<<<<<< CURRENT main", repo.Read("f.txt"));

        var again = (await stack.ConflictEditor.ReadAsync("f.txt"))!;
        Assert.Equal(["B-main", null], again.Working.Saved);

        snapshot = stack.Sessions.Current!;
        var merged = ConflictMerge.Build(again.Document!, ["B-main", "E-feat"], again.Working.LineEnding);
        var resolved = await stack.ConflictEditor.WriteAsync(new ConflictWriteRequest(snapshot.Session.Id, snapshot.Revision, "f.txt", merged, again.Working) { Stage = true });

        Assert.True(resolved.Outcome.IsSuccess, resolved.Outcome.Message);
        Assert.Equal("Resolved 'f.txt' · no conflicts left", resolved.Outcome.Message);
        Assert.Equal("a\nB-main\nc\nd\nE-feat\n", repo.Read("f.txt"));
        Assert.Empty((await repo.GitAsync("ls-files", "-u")).Trim());
        await repo.GitAsync("commit", "-q", "--no-edit");
    }

    [Fact]
    public async Task A_write_after_another_tool_changed_the_file_is_refused()
    {
        var repo = await MergedAsync();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var file = (await stack.ConflictEditor.ReadAsync("f.txt"))!;
        repo.Write("f.txt", "edited elsewhere\n");
        var snapshot = stack.Sessions.Current!;

        var result = await stack.ConflictEditor.WriteAsync(new ConflictWriteRequest(snapshot.Session.Id, snapshot.Revision, "f.txt", "x\n", file.Working) { Stage = true });

        Assert.True(result.ChangedOnDisk);
        Assert.False(result.Outcome.IsSuccess);
        Assert.Equal("edited elsewhere\n", repo.Read("f.txt"));
        Assert.NotEmpty((await repo.GitAsync("ls-files", "-u")).Trim());
    }

    [Fact]
    public async Task Taking_a_side_resolves_the_file()
    {
        var repo = await MergedAsync();
        var stack = new RealStack();
        await stack.OpenAsync(repo.Root);
        var snapshot = stack.Sessions.Current!;

        var outcome = await stack.ConflictEditor.TakeSideAsync(new ConflictSideRequest(snapshot.Session.Id, snapshot.Revision, "f.txt", ConflictSide.Theirs, "incoming"));

        Assert.True(outcome.IsSuccess, outcome.Message);
        Assert.Equal("a\nB-feat\nc\nd\nE-feat\n", repo.Read("f.txt"));
        Assert.Empty((await repo.GitAsync("ls-files", "-u")).Trim());
    }
}
