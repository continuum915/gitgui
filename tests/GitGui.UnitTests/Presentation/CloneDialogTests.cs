using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The Clone repository dialog, its entry points, progress and toasts.</summary>
public sealed class CloneDialogTests
{
    private const string Url = "https://github.com/acme/ledger.git";
    private const string Ledger = @"C:\repos\ledger";

    private readonly Ui _ui = new();

    private FakeCreate Create => _ui.H.Create;

    private async Task StartAsync()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        _ui.H.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
    }

    private static void Confirm(DialogViewModel dialog) =>
        dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.Execute(null);

    [Theory]
    [InlineData("https://github.com/acme/ledger.git", "ledger")]
    [InlineData("git@github.com:acme/ledger.git", "ledger")]
    [InlineData("ssh://git@host:2222/team/api/", "api")]
    [InlineData(@"C:\src\ledger", "ledger")]
    public void The_folder_name_comes_from_the_url(string url, string name) => Assert.Equal(name, CloneForm.NameFromUrl(url));

    [Theory]
    [InlineData("https://github.com/acme/ledger.git", true)]
    [InlineData("git@github.com:acme/ledger.git", true)]
    [InlineData("hello world", false)]
    [InlineData("just some text", false)]
    [InlineData("", false)]
    public void Only_text_that_looks_like_a_git_url_is_taken_from_the_clipboard(string text, bool taken) =>
        Assert.Equal(taken, CloneForm.LooksLikeGitUrl(text));

    [Fact]
    public async Task The_dialog_defaults_to_the_folder_of_the_last_repository_and_follows_the_url()
    {
        await StartAsync();
        var (dialog, form) = _ui.Create.CloneDialog();

        Assert.Equal(@"C:\repos", form.Location);
        Assert.False(form.CanSubmit);
        Assert.False(dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.CanExecute(null));

        form.OfferClipboard(Url);
        Assert.Equal(("ledger", true), (form.FolderName, form.CanSubmit));
        Assert.Equal($"git clone -- {Url} {Ledger}", dialog.Command);

        form.FolderName = "books";
        form.Url = "https://github.com/acme/other.git";
        Assert.Equal("books", form.FolderName); // edited by hand: no longer follows the URL
    }

    [Fact]
    public async Task An_azure_devops_project_page_gets_the_repository_url_suggested_and_one_click_takes_it()
    {
        await StartAsync();
        var (dialog, form) = _ui.Create.CloneDialog();

        form.Url = "https://dev.azure.com/octocat/Modeler";

        Assert.True(form.HasHint);
        Assert.Equal("This is an Azure DevOps project page, not a repository. Its clone URL is usually:", form.HintText);
        Assert.Equal("https://dev.azure.com/octocat/Modeler/_git/Modeler", form.Hint!.Suggested);
        Assert.True(form.CanSubmit); // a hint, not a block

        form.UseHintCommand.Execute(null);

        Assert.Equal("https://dev.azure.com/octocat/Modeler/_git/Modeler", form.Url);
        Assert.False(form.HasHint);
        Assert.Equal("Modeler", form.FolderName);
        Assert.Equal(@"git clone -- https://dev.azure.com/octocat/Modeler/_git/Modeler C:\repos\Modeler", dialog.Command);
    }

    [Fact]
    public async Task A_target_that_is_not_empty_disables_clone_and_says_why()
    {
        await StartAsync();
        Create.Targets[Ledger] = CreateTargetState.NotEmpty;
        var (dialog, form) = _ui.Create.CloneDialog();

        form.Url = Url;

        Assert.False(form.CanSubmit);
        Assert.Equal($"{Ledger} already exists and is not empty.", form.Problem);
        Assert.False(dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed).Command.CanExecute(null));
    }

    [Fact]
    public async Task Cloning_opens_the_clone_adds_it_to_recents_and_says_which_branch()
    {
        await StartAsync();

        var run = _ui.Create.ShowCloneDialogCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        ((CloneForm)dialog.Body!).Url = Url;
        Confirm(dialog);
        await run;

        Assert.Equal([(Url, Ledger)], Create.CloneCalls);
        Assert.Equal(Ledger, _ui.Bar.ActiveRoot);
        Assert.Equal(Ledger, _ui.Bar.Recents[0]);
        Assert.Contains(_ui.Picker.Lists.Recents, row => row.Path == Harness.RepoA);
        Assert.Equal("Cloned ledger · on main", _ui.State.Message);
    }

    [Fact]
    public async Task Progress_shows_in_the_busy_text_and_is_cleared_when_the_clone_ends()
    {
        await StartAsync();
        var gate = new TaskCompletionSource();
        Create.CloneHook = async (progress, token) =>
        {
            progress?.Report(new GitProgress("Receiving objects", 42));
            await gate.Task.WaitAsync(token);
        };

        var run = _ui.Create.ShowCloneDialogCommand.ExecuteAsync(null);
        var dialog = (DialogViewModel)_ui.Overlay.Dialog!;
        ((CloneForm)dialog.Body!).Url = Url;
        Confirm(dialog);
        await Ui.UntilAsync(() => _ui.StatusBar.Progress.HasPercent);

        Assert.Equal("Cloning ledger · Receiving objects 42%", _ui.StatusBar.Progress.Text);
        Assert.Equal(42, _ui.StatusBar.Progress.Percent);
        Assert.False(_ui.Create.ShowCloneDialogCommand.CanExecute(null));
        gate.SetResult();
        await run;

        Assert.Null(_ui.State.Progress);
        Assert.Equal(string.Empty, _ui.StatusBar.Progress.Text);
    }

    [Fact]
    public async Task Cancel_from_the_status_bar_stops_the_clone_with_a_warning()
    {
        await StartAsync();
        Create.CloneHook = (_, token) => Task.Delay(Timeout.Infinite, token);

        var run = _ui.Create.ShowCloneDialogCommand.ExecuteAsync(null);
        var dialog = (DialogViewModel)_ui.Overlay.Dialog!;
        ((CloneForm)dialog.Body!).Url = Url;
        Confirm(dialog);
        await Ui.UntilAsync(() => _ui.State.IsBusy);
        _ui.StatusBar.Progress.CancelCommand.Execute(null);
        await run;

        Assert.True(_ui.State.IsWarning);
        Assert.Equal("Cloning ledger was cancelled. Nothing was left on disk.", _ui.State.Message);
        Assert.Equal(Harness.RepoA, _ui.Bar.ActiveRoot);
    }

    [Fact]
    public async Task A_failure_is_an_error_toast_with_details()
    {
        await StartAsync();
        Create.Failure = new GitCommandException("Git could not sign in to github.com. Sign in with Git Credential Manager or set up an SSH key, then try again.",
            new GitCommandResult(128, "", "fatal: Authentication failed"));

        var run = _ui.Create.ShowCloneDialogCommand.ExecuteAsync(null);
        var dialog = (DialogViewModel)_ui.Overlay.Dialog!;
        ((CloneForm)dialog.Body!).Url = Url;
        Confirm(dialog);
        await run;

        Assert.True(_ui.State.IsError);
        Assert.StartsWith("Git could not sign in to github.com.", _ui.State.Message);
        Assert.Contains("Authentication failed", _ui.State.Details);
    }

    [Fact]
    public async Task The_palette_lists_clone_and_the_menu_closes_when_the_dialog_opens()
    {
        await StartAsync();
        _ui.Palette.IsOpen = true;
        _ui.Palette.Filter = "clone";
        Assert.Equal("Clone repository…", _ui.Palette.Rows[0].Label);
        _ui.Palette.IsOpen = false;

        _ui.Picker.IsOpen = true;
        var run = _ui.Create.ShowCloneDialogCommand.ExecuteAsync(null);
        Assert.False(_ui.Picker.IsOpen);
        _ui.Overlay.Dialog!.Close("cancel");
        await run;
        Assert.Empty(Create.CloneCalls);
    }
}
