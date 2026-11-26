using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>
/// Set upstream… from the row menu: the dialog tracking something, tracking nothing with the
/// same-named remote branch preselected, a gone upstream, and no remote branches at all.
/// </summary>
public sealed class BranchUpstreamTests
{
    private const string Spike = "spike/audit-trail";
    private const string Rounding = "fix/rounding";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> StartAsync(Action<FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.SidebarLists.Branches.Count == 4);
        await ui.SettleAsync();
        return ui;
    }

    private static BranchUpstreamForm? Form(UiDriver ui) => ui.Ui.Overlay.Dialog?.Body as BranchUpstreamForm;

    // Shift+F10 on the row, then Set upstream… (the second item).
    private static async Task OpenAsync(UiDriver ui, string branch)
    {
        var row = ui.Find<Button>($"Branch {branch}");
        row.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);
        Assert.True(row.ContextMenu!.IsOpen);
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Down);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => Form(ui) is not null);
        await ui.SettleAsync();
    }

    private static Task CloseAsync(UiDriver ui)
    {
        ui.Ui.Overlay.Dialog!.Close("cancel");
        return ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Changing_the_tracked_upstream_from_the_row_menu_toasts(string theme)
    {
        using var ui = await StartAsync();

        await OpenAsync(ui, SampleRepository.Branch);
        var dialog = ui.Ui.Overlay.Dialog!;
        Assert.Equal($"Upstream of {SampleRepository.Branch}", dialog.Title);
        Assert.Equal($"Tracks origin/{SampleRepository.Branch} · 1 ahead", ui.Find<TextBlock>("Current upstream").Text);
        Assert.Equal($"origin/{SampleRepository.Branch}", Form(ui)!.Selected?.Name);
        Assert.False(ui.Find<Button>("Set upstream").IsEffectivelyEnabled);
        Assert.True(ui.Find<Button>("Stop tracking").IsEffectivelyEnabled);
        Assert.NotNull(ui.Find<TextBlock>("Remote origin"));
        Assert.NotNull(ui.Find<TextBox>("Filter remote branches"));
        ui.Render("branch-upstream-tracked", Theme(theme));

        await ui.ClickAsync("Upstream choice origin/main");
        Assert.Equal($"git branch --set-upstream-to=origin/main -- {SampleRepository.Branch}", dialog.Command);
        Assert.True(ui.Find<Button>("Set upstream").IsEffectivelyEnabled);
        await ui.ClickAsync("Set upstream");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == $"{SampleRepository.Branch} now tracks origin/main");
        await ui.SettleAsync();

        Assert.Equal([(SampleRepository.Branch, (string?)"origin/main")], ui.Git.SetUpstreamCalls);
        Assert.Null(ui.Ui.Overlay.Dialog);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Tracking_nothing_preselects_the_same_name_and_a_gone_upstream_is_named(string theme)
    {
        using var ui = await StartAsync(git =>
        {
            git.Branches.Add(new("origin/" + Spike, "refs/remotes/origin/" + Spike, "0d3c5e80d1e2") { IsRemote = true, Remote = "origin", TipSubject = "Spike: audit trail" });
            var index = git.Branches.FindIndex(branch => branch.Name == Rounding);
            git.Branches[index] = git.Branches[index] with { Upstream = "origin/" + Rounding, UpstreamGone = true };
        });

        await OpenAsync(ui, Spike);
        Assert.Equal("Tracks nothing", ui.Find<TextBlock>("Current upstream").Text);
        Assert.Equal("origin/" + Spike, Form(ui)!.Selected?.Name);
        Assert.Empty(ui.FindAll<Button>("Stop tracking"));
        Assert.True(ui.Find<Button>("Set upstream").IsEffectivelyEnabled);
        Assert.Equal($"git branch --set-upstream-to=origin/{Spike} -- {Spike}", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("branch-upstream-untracked", Theme(theme));
        await CloseAsync(ui);

        await OpenAsync(ui, Rounding);
        Assert.Equal($"Tracks origin/{Rounding}, which no longer exists", ui.Find<TextBlock>("Current upstream").Text);
        Assert.Null(Form(ui)!.Selected);
        Assert.False(ui.Find<Button>("Set upstream").IsEffectivelyEnabled);
        Assert.Equal($"git branch --unset-upstream -- {Rounding}", ui.Ui.Overlay.Dialog!.Command);
        ui.Render("branch-upstream-gone", Theme(theme));

        await ui.ClickAsync("Stop tracking");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message == $"{Rounding} no longer tracks an upstream");
        Assert.Equal([(Rounding, (string?)null)], ui.Git.SetUpstreamCalls);
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Without_remote_branches_the_dialog_says_Push_publishes_it(string theme)
    {
        using var ui = await StartAsync(git => git.Branches.RemoveAll(branch => branch.IsRemote));

        await OpenAsync(ui, Spike);

        var dialog = ui.Ui.Overlay.Dialog!;
        Assert.Equal(["No remote branches yet. Push the branch to publish it."], dialog.Callouts.Select(callout => callout.Text));
        Assert.Empty(ui.FindAll<TextBox>("Filter remote branches"));
        Assert.False(ui.Find<Button>("Set upstream").IsEffectivelyEnabled);
        Assert.False(dialog.HasCommand);
        ui.Render("branch-upstream-no-remotes", Theme(theme));
        BindingErrors.AssertNone();
    }
}
