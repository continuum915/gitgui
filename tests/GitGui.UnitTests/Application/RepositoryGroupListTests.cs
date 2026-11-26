using GitGui.Application.Preferences;
using GitGui.Domain.App;

namespace GitGui.UnitTests.Application;

/// <summary>The pure group rules and limits.</summary>
public sealed class RepositoryGroupListTests
{
    private static readonly IReadOnlyList<RepositoryGroup> WorkAndHome =
    [
        new("Home", [@"C:\src\photos"]),
        new("Work", [@"C:\src\api", @"C:\src\ledger"])
    ];

    [Fact]
    public void Normalize_trims_names_drops_empty_ones_merges_names_ignoring_case_and_sorts()
    {
        var groups = RepositoryGroupList.Normalize(
        [
            new("  work ", [@"C:\src\web"]) { Collapsed = true },
            new("", [@"C:\src\lost"]),
            new("   ", []),
            new("Work", [@"C:\src\api"]),
            new("archive", [])
        ]);

        Assert.Equal(["archive", "work"], groups.Select(group => group.Name));
        Assert.Equal([@"C:\src\api", @"C:\src\web"], groups[1].Paths);
        Assert.True(groups[1].Collapsed);
    }

    [Fact]
    public void Normalize_keeps_the_first_of_duplicate_paths_with_the_recents_comparer()
    {
        var groups = RepositoryGroupList.Normalize(
        [
            new("B", [@"C:\src\api", @"C:\src\api"]),
            new("A", [@"C:\SRC\API", "", @"C:\src\web"])
        ]);

        Assert.Equal([@"C:\src\api"], groups.Single(group => group.Name == "B").Paths);
        var expectedA = OperatingSystem.IsWindows() ? [@"C:\src\web"] : new[] { @"C:\SRC\API", @"C:\src\web" };
        Assert.Equal(expectedA, groups.Single(group => group.Name == "A").Paths);
    }

    [Fact]
    public void Members_are_sorted_by_folder_name_ignoring_case()
    {
        var groups = RepositoryGroupList.Normalize([new("Work", [@"D:\zeta\Web", @"C:\x\api", @"E:\Ledger"])]);

        Assert.Equal([@"C:\x\api", @"E:\Ledger", @"D:\zeta\Web"], groups[0].Paths);
    }

    [Fact]
    public void Adding_to_a_group_moves_the_repository_out_of_any_other()
    {
        var change = RepositoryGroupList.Add(WorkAndHome, "home", @"C:\src\api");

        Assert.False(change.IsRefused);
        Assert.Equal([@"C:\src\api", @"C:\src\photos"], change.Groups[0].Paths);
        Assert.Equal([@"C:\src\ledger"], change.Groups[1].Paths);
        Assert.Equal("Home", RepositoryGroupList.GroupOf(change.Groups, @"C:\src\api")?.Name);
    }

    [Fact]
    public void Adding_to_a_group_that_no_longer_exists_is_refused()
    {
        var change = RepositoryGroupList.Add(WorkAndHome, "Gone", @"C:\src\api");

        Assert.Equal("The group Gone no longer exists.", change.Refusal);
        Assert.Same(WorkAndHome, change.Groups);
    }

    [Fact]
    public void Creating_a_group_with_a_repository_moves_it_there()
    {
        var change = RepositoryGroupList.Create(WorkAndHome, "  Tools ", @"C:\src\ledger");

        Assert.Equal(["Home", "Tools", "Work"], change.Groups.Select(group => group.Name));
        Assert.Equal([@"C:\src\ledger"], change.Groups[1].Paths);
        Assert.Equal([@"C:\src\api"], change.Groups[2].Paths);
    }

    [Theory]
    [InlineData("work", "A group named Work already exists")]
    [InlineData("  ", "Enter a name for the group.")]
    [InlineData("", "Enter a name for the group.")]
    public void A_new_name_must_be_unused_ignoring_case_and_not_empty(string name, string refusal)
    {
        var change = RepositoryGroupList.Create(WorkAndHome, name, @"C:\src\new");

        Assert.Equal(refusal, change.Refusal);
        Assert.Same(WorkAndHome, change.Groups);
    }

    [Fact]
    public void Renaming_follows_the_same_rules_and_allows_a_change_of_case()
    {
        Assert.Equal("A group named Home already exists", RepositoryGroupList.Rename(WorkAndHome, "Work", "HOME").Refusal);
        Assert.Equal("Enter a name for the group.", RepositoryGroupList.Rename(WorkAndHome, "Work", " ").Refusal);

        var cased = RepositoryGroupList.Rename(WorkAndHome, "Work", "WORK");
        Assert.Equal(["Home", "WORK"], cased.Groups.Select(group => group.Name));

        var renamed = RepositoryGroupList.Rename(WorkAndHome, "Work", " Archive ");
        Assert.Equal(["Archive", "Home"], renamed.Groups.Select(group => group.Name));
        Assert.Equal([@"C:\src\api", @"C:\src\ledger"], renamed.Groups[0].Paths);
    }

    [Fact]
    public void Removing_deleting_and_collapsing_change_only_the_groups()
    {
        Assert.Equal([@"C:\src\ledger"], RepositoryGroupList.Remove(WorkAndHome, @"C:\src\api").Groups[1].Paths);
        Assert.Equal(["Work"], RepositoryGroupList.Delete(WorkAndHome, "home").Groups.Select(group => group.Name));

        var collapsed = RepositoryGroupList.SetCollapsed(WorkAndHome, "Work", true).Groups;
        Assert.Equal([false, true], collapsed.Select(group => group.Collapsed));
        Assert.False(RepositoryGroupList.SetCollapsed(collapsed, "Work", false).Groups[1].Collapsed);
    }

    [Fact]
    public void Fifty_groups_is_the_limit()
    {
        var groups = Enumerable.Range(1, RepositoryGroupList.GroupLimit).Select(i => new RepositoryGroup($"G{i:00}", [])).ToArray();

        var change = RepositoryGroupList.Create(groups, "One more", null);

        Assert.Equal("There can be at most 50 groups. Delete a group first.", change.Refusal);
        Assert.False(RepositoryGroupList.Create(groups[..^1], "One more", null).IsRefused);
    }

    [Fact]
    public void Five_hundred_grouped_repositories_is_the_limit_but_a_move_is_still_allowed()
    {
        var full = new RepositoryGroup[]
        {
            new("A", Enumerable.Range(1, 250).Select(i => $@"C:\a\r{i}").ToArray()),
            new("B", Enumerable.Range(1, 250).Select(i => $@"C:\b\r{i}").ToArray())
        };
        const string refusal = "Groups can hold at most 500 repositories in all. Remove one from a group first.";

        Assert.Equal(refusal, RepositoryGroupList.Add(full, "A", @"C:\new").Refusal);
        Assert.Equal(refusal, RepositoryGroupList.Create(full, "C", @"C:\new").Refusal);
        Assert.False(RepositoryGroupList.Add(full, "A", @"C:\b\r1").IsRefused);
        Assert.False(RepositoryGroupList.Create(full, "C", @"C:\b\r1").IsRefused);
    }

    [Theory]
    [InlineData(@"C:\src\ledger", "ledger")]
    [InlineData(@"C:\src\ledger\", "ledger")]
    [InlineData("/home/me/web", "web")]
    [InlineData(@"C:\", "C:")]
    public void Folder_names_are_the_last_folder(string path, string name) => Assert.Equal(name, RepositoryGroupText.FolderName(path));
}
