using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>The branch picker's REMOTE rows check the branch out.</summary>
public sealed class RemoteCheckoutPickerTests
{
    private const string Fx = "origin/" + SampleRepository.RemoteOnly;

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static async Task<UiDriver> OpenPickerAsync(Action<GitGui.UnitTests.Support.FakeGit>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            arrange?.Invoke(git);
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        await ui.ClickAsync("Branches");
        await ui.UntilAsync(() => ui.Ui.BranchFilter.Remote.Count > 0);
        await ui.SettleAsync();
        return ui;
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Remote_rows_show_what_they_create_and_tracked_ones_are_left_out(string theme)
    {
        using var ui = await OpenPickerAsync();

        Assert.Equal([Fx], ui.Ui.BranchFilter.Remote.Select(row => row.Name)); // origin/main and origin/feature/transfer-limits are tracked
        var row = ui.Find<Button>($"Check out {Fx}");
        Assert.True(row.IsEffectivelyEnabled);
        Assert.DoesNotContain("placeholder", row.Classes);
        ui.Render("branch-picker-remote", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Clicking_a_remote_row_checks_it_out_and_closes_the_picker()
    {
        using var ui = await OpenPickerAsync();

        await ui.ClickAsync($"Check out {Fx}");
        await ui.UntilAsync(() => ui.Git.CheckOutRemoteCalls.Count == 1);

        Assert.Equal((SampleRepository.RemoteOnly, Fx), ui.Git.CheckOutRemoteCalls[0]);
        Assert.False(ui.Ui.Branches.IsOpen);
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith($"Created {SampleRepository.RemoteOnly} from {Fx}", StringComparison.Ordinal) == true);
    }

    [AvaloniaFact]
    public async Task Typing_the_branch_name_and_enter_checks_it_out()
    {
        using var ui = await OpenPickerAsync();

        await ui.TypeAsync(ui.Find<TextBox>("Filter branches"), SampleRepository.RemoteOnly);
        Assert.False(ui.Ui.BranchFilter.HasCreate);
        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Git.CheckOutRemoteCalls.Count == 1);

        Assert.Equal((SampleRepository.RemoteOnly, Fx), ui.Git.CheckOutRemoteCalls[0]);
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_taken_name_opens_a_dialog_with_another_name(string theme)
    {
        using var ui = await OpenPickerAsync(git =>
            git.Branches.Add(new GitBranch(SampleRepository.RemoteOnly, "refs/heads/" + SampleRepository.RemoteOnly, "0a0b0c0d0e0f") { TipSubject = "Old FX experiment" }));

        await ui.ClickAsync($"Check out {Fx}");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is { Body: RemoteCheckoutForm });
        await ui.SettleAsync();
        Assert.Equal($"{SampleRepository.RemoteOnly}-origin", ui.Find<TextBox>("New branch name").Text);
        ui.Render("remote-checkout-name", Theme(theme));
        BindingErrors.AssertNone();

        await ui.PressAsync(Key.Enter);
        await ui.UntilAsync(() => ui.Git.CheckOutRemoteCalls.Count == 1);
        Assert.Equal(($"{SampleRepository.RemoteOnly}-origin", Fx), ui.Git.CheckOutRemoteCalls[0]);
    }
}
