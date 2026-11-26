using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Clicking a stash shows its header, files and diff in the main pane.</summary>
public sealed class StashDetailTests
{
    private const string Message = "half-done audit log export";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static GitCommitSummary Summary(string id) => new(id, "stash", "Ann", DateTimeOffset.Now, []);

    // Tall enough that STASHES, below branches, remotes and tags, is in view.
    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange, height: 1180);
        var audit = FakeStash.Make(Message, branch: SampleRepository.Branch, id: "5e7a1b2c3d4e5f60718293a4b5c6d7e8f9a0b1c2", date: DateTimeOffset.Now.AddMinutes(-40), untracked: true);
        ui.Ui.H.Stash.Add(FakeStash.Make("WIP on fix/rounding", branch: "fix/rounding", date: DateTimeOffset.Now.AddDays(-2)), audit);
        ui.Git.Details[audit.Id] = new GitCommitDetails(Summary(audit.Id), "stash",
        [
            new GitCommitFile("src/Ledger/Audit/AuditLogExporter.cs", null, GitFileState.Modified) { Added = 24, Deleted = 6 },
            new GitCommitFile("src/Ledger/Audit/AuditEntry.cs", null, GitFileState.Modified) { Added = 3, Deleted = 1 },
        ]);
        ui.Git.Details[audit.UntrackedId!] = new GitCommitDetails(Summary(audit.UntrackedId!), "untracked",
            [new GitCommitFile("docs/audit-export.md", null, GitFileState.Added) { Added = 12, Deleted = 0 }]);
        ui.Ui.Stashes.Reload();
        await ui.UntilAsync(() => ui.Ui.Stashes.Count == 2);
        await ui.SettleAsync();
        return ui;
    }

    private static async Task OpenStashAsync(UiDriver ui)
    {
        await ui.ClickAsync($"Stash {Message}");
        await ui.UntilAsync(() => ui.Ui.Diff.Title.EndsWith("stash@{0}", StringComparison.Ordinal) && ui.Ui.Diff.Lines.Count > 0);
        await ui.SettleAsync();
    }

    private static async Task ClickItemAsync(UiDriver ui, string list, int index)
    {
        var item = ui.Find<ListBox>(list).GetVisualDescendants().OfType<ListBoxItem>().ElementAt(index);
        await ui.ClickAsync(item);
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Clicking_a_stash_shows_its_header_files_and_first_files_diff(string theme)
    {
        using var ui = await StartAsync();

        await OpenStashAsync(ui);

        Assert.True(ui.Find<Border>("Stash header").IsEffectivelyVisible);
        Assert.Equal(3, ui.Find<ListBox>("Files in the stash").ItemCount);
        Assert.Equal("AuditLogExporter.cs", ui.Ui.Diff.Header?.Name);
        Assert.Equal("stash@{0}", ui.Ui.Diff.Header?.Side);
        Assert.True(ui.Find<Button>("Apply and keep").IsEffectivelyEnabled);
        Assert.True(ui.Find<Button>("Drop stash").IsEffectivelyEnabled);
        Assert.Contains("sel", ui.Find<Button>($"Stash {Message}").Classes);
        Assert.DoesNotContain("sel", ui.Find<Button>("Changes view").Classes);
        Assert.True(ui.Ui.Workspace.IsChanges); // the middle pane stays where it is
        ui.Render("stash-detail", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Picking_a_file_shows_its_diff_and_split_applies()
    {
        using var ui = await StartAsync();
        await OpenStashAsync(ui);

        await ClickItemAsync(ui, "Files in the stash", 2);
        await ui.UntilAsync(() => ui.Ui.Diff.Header?.Name == "audit-export.md");
        await ui.ClickAsync("Split");
        await ui.UntilAsync(() => ui.Ui.Diff.Layout.IsSplit);
        await ui.SettleAsync();

        Assert.Equal("A", ui.Ui.Diff.Header?.Badge); // saved with -u: an added file
        Assert.All(ui.Ui.Diff.Rows, row => Assert.IsNotType<DiffLineViewModel>(row));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_a_change_clears_the_stash_and_shows_the_change()
    {
        using var ui = await StartAsync();
        await OpenStashAsync(ui);

        await ClickItemAsync(ui, "Unstaged changes", 0);

        Assert.Empty(ui.FindAll<Border>("Stash header"));
        Assert.DoesNotContain("sel", ui.Find<Button>($"Stash {Message}").Classes);
        Assert.Contains("sel", ui.Find<Button>("Changes view").Classes);
        await ui.UntilAsync(() => ui.Ui.Diff.Header?.Side != "stash@{0}");
    }

    [AvaloniaFact]
    public async Task Apply_and_keep_restores_without_removing_the_stash()
    {
        using var ui = await StartAsync();
        await OpenStashAsync(ui);

        await ui.ClickAsync("Apply and keep");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast is not null);

        Assert.Equal((0, false), Assert.Single(ui.Ui.H.Stash.ApplyCalls));
        Assert.Equal(2, ui.Ui.Stashes.Count);
        Assert.True(ui.Find<Border>("Stash header").IsEffectivelyVisible);
    }
}
