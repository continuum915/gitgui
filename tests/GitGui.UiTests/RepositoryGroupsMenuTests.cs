using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.Domain.App;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>Group sections in the repository menu (collapse, open marker, missing member).</summary>
public sealed class RepositoryGroupsMenuTests
{
    public const string Clone = @"C:\src\ledger-service";
    public const string Billing = @"C:\src\billing-api";
    public const string Payments = @"C:\src\payments";
    public const string Dotfiles = @"C:\src\dotfiles";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    /// <summary>The sample repository with two groups: Clients (the open clone, payments, a missing billing-api) and Tools, collapsed.</summary>
    internal static void Arrange(FakeGit git)
    {
        SampleRepository.Arrange(git);
        git.AddRepository(Payments, SampleRepository.Status());
        git.MissingDirectories.Add(Billing);
        git.State = git.State with
        {
            RecentRepositoryPaths = [SampleRepository.Root, SampleRepository.Other, Payments, @"C:\src\design-system"],
            RepositoryGroups = [new("Clients", [Clone, Billing, Payments]), new("Tools", [Dotfiles]) { Collapsed = true }]
        };
    }

    internal static async Task<UiDriver> OpenMenuAsync(Action<FakeGit> arrange)
    {
        var ui = await UiDriver.StartAsync(arrange);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0 && ui.Ui.Worktrees.Rows.Count == 3);
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.ClickAsync("Repository");
        await ui.UntilAsync(() => ui.Ui.Groups.HasGroups);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_menu_lists_groups_between_the_worktrees_and_the_recents(string theme)
    {
        using var ui = await OpenMenuAsync(Arrange);

        Assert.True(ui.Find<Button>("Group Clients").IsEffectivelyVisible);
        Assert.Equal("3", ui.Find<TextBlock>("Group Clients count").Text);
        Assert.Equal("1", ui.Find<TextBlock>("Group Tools count").Text);
        Assert.Empty(ui.FindAll<Button>("Grouped dotfiles")); // Tools is collapsed
        Assert.True(ui.Find<Button>("Grouped ledger-service").IsEffectivelyVisible);
        Assert.Equal([false, true, false], ui.Ui.Groups.Sections[0].Members.Select(member => member.IsOpen));
        Assert.True(ui.Ui.Groups.Sections[0].Members.Single(member => member.Path == Billing).IsMissing);

        // payments is grouped, so recents only list ledger-web and design-system.
        await ui.UntilAsync(() => ui.Ui.Picker.Lists.Recents.Count == 2);
        await ui.SettleAsync();
        Assert.Empty(ui.FindAll<Button>("payments"));
        Assert.True(ui.Find<Button>("ledger-web").IsEffectivelyVisible);
        ui.Render("repository-groups-menu", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_missing_member_offers_to_remove_it_from_its_group(string theme)
    {
        using var ui = await OpenMenuAsync(Arrange);

        await ui.ClickAsync("Grouped billing-api");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        await ui.SettleAsync();

        Assert.False(ui.Ui.Picker.IsOpen);
        Assert.Equal(@"C:\src\billing-api was not found.", ui.Ui.Overlay.Dialog!.Title);
        ui.Render("repository-groups-missing-dialog", Theme(theme));

        await ui.ClickAsync("Remove from group");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is null);

        Assert.Equal([Clone, Payments], ui.Git.SavedStates[^1].RepositoryGroups[0].Paths);
        Assert.Equal(2, ui.Ui.Groups.Sections[0].Members.Count);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Collapsing_a_group_is_kept_after_a_reload()
    {
        AppState saved;
        using (var ui = await OpenMenuAsync(Arrange))
        {
            await ui.ClickAsync("Group Clients");
            await ui.UntilAsync(() => ui.Ui.Groups.Sections[0].Collapsed);
            await ui.SettleAsync();
            Assert.Empty(ui.FindAll<Button>("Grouped payments"));
            saved = ui.Git.SavedStates[^1];
        }

        using var reloaded = await OpenMenuAsync(git =>
        {
            Arrange(git);
            git.State = saved;
        });

        Assert.Equal([true, true], reloaded.Ui.Groups.Sections.Select(section => section.Collapsed));
        Assert.Empty(reloaded.FindAll<Button>("Grouped payments"));
        Assert.True(reloaded.Find<Button>("Group Clients").IsEffectivelyVisible);

        await reloaded.ClickAsync("Group Clients");
        await reloaded.UntilAsync(() => reloaded.FindAll<Button>("Grouped payments").Any());
    }

    [AvaloniaFact]
    public async Task A_member_opens_the_repository()
    {
        using var ui = await OpenMenuAsync(Arrange);

        await ui.ClickAsync("Grouped payments");

        Assert.False(ui.Ui.Picker.IsOpen);
        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == Payments);
        await ui.ClickAsync("Repository");
        await ui.UntilAsync(() => ui.Ui.Groups.Sections[0].Members.Single(member => member.Path == Payments).IsOpen);
        Assert.Equal([Billing, Clone, Payments], ui.Ui.Groups.Sections[0].Members.Select(member => member.Path));
    }
}
