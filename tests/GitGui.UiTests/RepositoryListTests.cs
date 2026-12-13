using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.VisualTree;
using GitGui.App.Views;
using GitGui.Domain.App;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The repository list at the window's left edge: groups, recents, folded worktrees, the filter, and the rail.</summary>
public sealed class RepositoryListTests
{
    private const string Payments = @"C:\src\payments";
    private const string Refunds = @"C:\src\payments.refunds";
    private const string Tools = @"C:\tools\dev-scripts";
    private const string Gone = @"C:\src\billing-api";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync()
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.Worktrees.OtherClones.Add([FakeWorktrees.Make(Payments, "main", main: true), FakeWorktrees.Make(Refunds, "hotfix/refund-rounding")]);
            foreach (var path in new[] { Payments, Refunds, Tools, SampleRepository.Other })
            {
                git.AddRepository(path, SampleRepository.Status());
            }

            git.MissingDirectories.Add(Gone);
            git.State = git.State with
            {
                RecentRepositoryPaths = [SampleRepository.Root, Refunds, SampleRepository.Other, Tools],
                RepositoryGroups = [new RepositoryGroup("Clients", [Gone, @"C:\src\ledger-service", Payments]), new RepositoryGroup("Tools", [Tools])]
            };
        }, repositoryList: true);
        await ui.UntilAsync(() => ui.Ui.Worktrees.Rows.Count == 3);
        await ui.UntilAsync(() => ui.Ui.Repositories.Sections.SelectMany(section => section.Clones).Any(clone => clone is { Name: "payments", WorktreeCount: 2 }));
        ui.Ui.Overlay.CloseToastCommand.Execute(null);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Groups_then_recents_show_with_the_open_clone_selected_and_its_worktree_named(string theme)
    {
        using var ui = await StartAsync();

        Assert.True(ui.Find<Button>("Repository ledger-service").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Repository billing-api").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Repository ledger-web").IsEffectivelyVisible);
        Assert.Equal("› limits", ui.Find<TextBlock>("Open worktree name").Text);
        Assert.Equal("5", ui.Find<TextBlock>("Repository list count").Text);
        Assert.DoesNotContain(ui.FindAll<Button>("Worktree rounding in the list"), button => button.IsEffectivelyVisible);
        ui.Render("repository-list", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Typing_in_the_filter_finds_a_branch_and_unfolds_its_clone(string theme)
    {
        using var ui = await StartAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter repositories"), "round");

        Assert.True(ui.Find<Button>("Worktree rounding in the list").IsEffectivelyVisible);
        Assert.True(ui.Find<Button>("Worktree refunds in the list").IsEffectivelyVisible);
        Assert.DoesNotContain(ui.FindAll<Button>("Repository ledger-web"), button => button.IsEffectivelyVisible);
        Assert.Equal("2 of 5", ui.Find<TextBlock>("Repository list count").Text);
        ui.Render("repository-list-filtered", Theme(theme));

        await ui.PressAsync(Key.Escape);

        Assert.Equal(string.Empty, ui.Ui.Repositories.Filter);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_a_worktree_of_another_clone_opens_it()
    {
        using var ui = await StartAsync();
        await ui.ClickAsync("Worktrees of payments");

        await ui.ClickAsync("Worktree refunds in the list");

        await ui.UntilAsync(() => ui.Ui.Bar.ActiveRoot == Refunds);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_list_collapses_to_a_rail_and_Ctrl_E_brings_it_back_with_the_filter_focused(string theme)
    {
        using var ui = await StartAsync();

        await ui.ClickAsync("Collapse repository list");

        Assert.True(ui.Find<Button>("Repository ledger-service in the rail").IsEffectivelyVisible);
        Assert.Equal("LS", ui.Find<Button>("Repository ledger-service in the rail").Content);
        Assert.DoesNotContain(ui.FindAll<TextBox>("Filter repositories"), box => box.IsEffectivelyVisible);
        ui.Render("repository-list-rail", Theme(theme));

        await ui.PressAsync(Key.E, RawInputModifiers.Control);

        Assert.True(ui.Ui.Repositories.Mode.IsExpanded);
        await ui.UntilAsync(() => ui.FindAll<TextBox>("Filter repositories").Any(box => box.IsFocused));
        Assert.Equal(RepositoryListMode.Expanded, ui.Git.SavedStates[^1].Settings!.RepositoryList);
    }

    [AvaloniaFact]
    public async Task Ctrl_Shift_B_hides_and_shows_the_list()
    {
        using var ui = await StartAsync();

        await ui.PressAsync(Key.B, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.False(ui.Window.GetVisualDescendants().OfType<RepositoryListView>().Single().IsEffectivelyVisible);

        await ui.PressAsync(Key.B, RawInputModifiers.Control | RawInputModifiers.Shift);

        Assert.True(ui.Find<TextBox>("Filter repositories").IsEffectivelyVisible);
    }
}
