using GitGui.Domain.Git;
using GitGui.Infrastructure.Git;

namespace GitGui.UnitTests;

public sealed class GitStatusParserTests
{
    [Fact]
    public void Parse_ParsesBranchAndFileEntries()
    {
        var parser = new GitStatusParser();
        var payload =
            "# branch.head main\0" +
            "# branch.upstream origin/main\0" +
            "# branch.ab +2 -1\0" +
            "1 M. N... 100644 100644 100644 abcdef1 abcdef2 src/File.cs\0" +
            "? notes.txt\0";

        var status = parser.Parse(payload);

        Assert.Equal("main", status.Branch.Head);
        Assert.Equal("origin/main", status.Branch.Upstream);
        Assert.Equal(2, status.Branch.AheadBy);
        Assert.Equal(1, status.Branch.BehindBy);
        Assert.False(status.HasConflicts);
        Assert.Collection(
            status.Files,
            file =>
            {
                Assert.Equal("src/File.cs", file.Path);
                Assert.Equal(GitFileState.Modified, file.IndexState);
                Assert.Equal(GitFileState.Unmodified, file.WorkTreeState);
            },
            file =>
            {
                Assert.Equal("notes.txt", file.Path);
                Assert.Equal(GitFileState.Untracked, file.IndexState);
                Assert.Equal(GitFileState.Untracked, file.WorkTreeState);
            });
    }

    [Fact]
    public void Parse_ParsesRenameAndConflictEntries()
    {
        var parser = new GitStatusParser();
        var payload =
            "# branch.head feature/worktrees\0" +
            "2 R. N... 100644 100644 100644 abcdef1 abcdef2 R100 src/NewName.cs\0src/OldName.cs\0" +
            "u UU N... 100644 100644 100644 100644 abcdef1 abcdef2 abcdef3 conflicted.txt\0";

        var status = parser.Parse(payload);

        Assert.True(status.HasConflicts);
        Assert.Equal(2, status.Files.Count);

        var renamed = status.Files[0];
        Assert.Equal("src/NewName.cs", renamed.Path);
        Assert.Equal("src/OldName.cs", renamed.OriginalPath);
        Assert.Equal(GitFileState.Renamed, renamed.IndexState);

        var conflicted = status.Files[1];
        Assert.Equal("conflicted.txt", conflicted.Path);
        Assert.True(conflicted.IsUnmerged);
        Assert.Equal(GitFileState.UpdatedButUnmerged, conflicted.IndexState);
    }
}
