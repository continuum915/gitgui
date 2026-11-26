using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;

namespace GitGui.UiTests;

/// <summary>A fetch refused by a stale lock file, the toast's "Remove lock file…" and its warning.</summary>
public sealed class LockFileTests
{
    private const string RefLock = "C:/src/ledger-service.limits/.git/refs/remotes/origin/main.lock";

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_lock_failure_offers_remove_lock_file_and_its_warning_removes_it(string theme)
    {
        using var ui = await UiDriver.StartAsync(git =>
        {
            SampleRepository.Arrange(git);
            git.FetchFailure = new GitCommandException(
                "Fetch failed: Git found a lock file (.git/refs/remotes/origin/main.lock). Another Git program may be running, or it was left behind.",
                new GitCommandResult(1, "", $"error: cannot lock ref 'refs/remotes/origin/main': Unable to create '{RefLock}': File exists.")) { LockPath = RefLock };
        });
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count > 0);
        ui.Ui.H.LockFileDisk.Files[RefLock] = ui.Ui.H.Time.GetUtcNow() - TimeSpan.FromMinutes(12);

        await ui.ClickAsync("Fetch");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.HasAction == true);
        Assert.True(ui.Ui.Overlay.Toast!.IsError);
        Assert.Equal("Remove lock file…", ui.Ui.Overlay.Toast.Action!.Label);
        ui.Render("lock-file-toast", Theme(theme));

        await ui.ClickAsync("Toast action");
        await ui.UntilAsync(() => ui.Ui.Overlay.Dialog is not null);
        Assert.Equal("Remove lock file", ui.Find<TextBlock>("Dialog title").Text);
        ui.Render("lock-file-dialog", Theme(theme));

        await ui.ClickAsync("Remove");
        await ui.UntilAsync(() => ui.Ui.Overlay.Toast?.Message.StartsWith("Removed", StringComparison.Ordinal) == true);
        Assert.Equal([RefLock], ui.Ui.H.LockFileDisk.Deleted);
        BindingErrors.AssertNone();
    }
}
