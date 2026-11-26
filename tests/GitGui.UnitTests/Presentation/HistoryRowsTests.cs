using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>History rows, ref pills, relative ages and the commit header.</summary>
public sealed class HistoryRowsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 12, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(0, "now", "just now")]
    [InlineData(-30, "now", "just now")] // a clock ahead of ours counts as now
    [InlineData(59, "now", "just now")]
    [InlineData(60, "1m", "1 minute ago")]
    [InlineData(150 * 60, "2h", "2 hours ago")]
    [InlineData(26 * 3600, "1d", "1 day ago")]
    [InlineData(9 * 86400, "1w", "1 week ago")]
    [InlineData(65 * 86400, "2mo", "2 months ago")]
    [InlineData(800 * 86400, "2y", "2 years ago")]
    public void Ages_are_compact_in_rows_and_in_words_in_the_header(int secondsAgo, string compact, string words)
    {
        var when = Now.AddSeconds(-secondsAgo);

        Assert.Equal(compact, RelativeAge.Short(when, Now));
        Assert.Equal(words, RelativeAge.Long(when, Now));
    }

    [Fact]
    public void A_row_shows_the_short_hash_author_age_and_pills_with_the_current_branch_first()
    {
        var commit = new GitCommitSummary("3f2a91c0d1e2f3a4", "Validate limits", "Mara Okafor", Now.AddHours(-2), ["91ac4d2"])
        {
            Refs =
            [
                new GitCommitRef("v2.4.0", GitRefKind.Tag),
                new GitCommitRef("origin/feature/x", GitRefKind.RemoteBranch),
                new GitCommitRef("main", GitRefKind.LocalBranch),
                new GitCommitRef("feature/x", GitRefKind.LocalBranch, IsHead: true),
            ]
        };

        var row = new CommitRowViewModel(commit, Now);

        Assert.Equal(("3f2a91c", "Mara Okafor", "2h"), (row.Hash, row.Author, row.Age));
        Assert.Equal(["feature/x", "main", "origin/feature/x", "◆ v2.4.0"], row.Refs.Select(pill => pill.Text));
        Assert.True(row.Refs[0].IsCurrent && row.Refs[0].IsLocal);
        Assert.True(row.Refs[2].IsRemote);
        Assert.True(row.Refs[3].IsTag);
        Assert.False(new CommitRowViewModel(commit with { Refs = [] }, Now).HasRefs);
    }

    [Fact]
    public void File_rows_split_the_path_and_show_counts_unless_binary()
    {
        var text = new CommitFileRowViewModel(new GitCommitFile("src/App/Program.cs", null, GitFileState.Modified) { Added = 9, Deleted = 2 });
        var binary = new CommitFileRowViewModel(new GitCommitFile("logo.png", null, GitFileState.Added));
        var renamed = new CommitFileRowViewModel(new GitCommitFile("docs/new.md", "docs/old.md", GitFileState.Renamed) { Added = 0, Deleted = 0 });

        Assert.Equal(("Program.cs", "src/App", "+9", "−2", true), (text.Name, text.Folder, text.AddedText, text.DeletedText, text.HasCounts));
        Assert.Equal(("A", false, string.Empty), (binary.Badge, binary.HasCounts, binary.Folder));
        Assert.Equal(("R", "docs/old.md → docs/new.md"), (renamed.Badge, renamed.Tooltip));
    }

    [Fact]
    public async Task Selecting_a_commit_fills_the_header_and_selects_its_first_file()
    {
        var ui = new Ui();
        var commit = new GitCommitSummary("abcdef0123456789", "Add limits", "Ann", DateTimeOffset.Now.AddMinutes(-5), [])
        {
            Refs = [new GitCommitRef("main", GitRefKind.LocalBranch, IsHead: true)]
        };
        ui.H.Git.Log.Add(commit);
        ui.H.Git.Details[commit.Id] = new GitCommitDetails(commit, "Add limits\n\nWhy we need them.\nRefs LED-1.",
        [
            new GitCommitFile("src/a.cs", null, GitFileState.Modified) { Added = 3, Deleted = 1 },
            new GitCommitFile("src/b.cs", null, GitFileState.Added) { Added = 10, Deleted = 0 },
        ]);
        ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        await ui.H.Sessions.OpenAsync(Harness.RepoA);
        ui.History.IsActive = true;
        await Ui.UntilAsync(() => ui.History.Commits.Count == 1);

        ui.History.SelectedCommit = ui.History.Commits[0];
        await Ui.UntilAsync(() => ui.History.Details.SelectedFile is not null);

        var details = ui.History.Details;
        Assert.Equal(("Add limits", "Ann", "5 minutes ago", "abcdef0"), (details.Subject, details.Author, details.Age, details.Hash));
        Assert.Equal("Why we need them.\nRefs LED-1.", details.Body); // the subject is not repeated
        Assert.Equal("main", Assert.Single(details.Refs).Text);
        Assert.Equal("src/a.cs", details.SelectedFile!.Path);
        await Ui.UntilAsync(() => ui.Diff.Header?.Name == "a.cs");
        Assert.Equal("abcdef0", ui.Diff.Header!.Side);

        ui.History.SelectedCommit = null;
        Assert.False(details.HasCommit);
        Assert.Same(MainPaneMessage.SelectCommit, ui.Workspace.MainContent);
    }
}
