using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UnitTests.Support;

namespace GitGui.UnitTests.Presentation;

/// <summary>The New repository dialog and its entry points.</summary>
public sealed class NewRepositoryDialogTests
{
    private const string Ledger = @"C:\repos\ledger";

    private readonly Ui _ui = new();

    private async Task StartAsync()
    {
        _ui.H.Git.AddRepository(Harness.RepoA, Harness.Status());
        _ui.H.Git.State = new AppState(Harness.RepoA, [Harness.RepoA]);
        await _ui.Bar.StartCommand.ExecuteAsync(null);
    }

    [Fact]
    public async Task The_dialog_shows_the_command_and_is_disabled_until_there_is_a_folder_name()
    {
        await StartAsync();
        var (dialog, form) = _ui.Create.NewDialog();
        var create = dialog.Buttons.Single(button => button.Result == DialogViewModel.Confirmed);

        Assert.Equal(@"C:\repos", form.Location);
        Assert.False(create.Command.CanExecute(null));
        Assert.Null(form.Problem); // nothing typed yet

        form.FolderName = "ledger";
        Assert.True(create.Command.CanExecute(null));
        Assert.Equal($"git init -b main -- {Ledger}", dialog.Command);
    }

    [Fact]
    public async Task A_folder_that_is_not_empty_disables_create_and_says_why()
    {
        await StartAsync();
        _ui.H.Create.Targets[Ledger] = CreateTargetState.NotEmpty;
        var (_, form) = _ui.Create.NewDialog();

        form.FolderName = "ledger";

        Assert.False(form.CanSubmit);
        Assert.Equal($"{Ledger} already exists and is not empty.", form.Problem);
    }

    [Fact]
    public async Task Creating_opens_the_new_repository_on_main()
    {
        await StartAsync();

        var run = _ui.Create.ShowNewDialogCommand.ExecuteAsync(null);
        var dialog = Assert.IsType<DialogViewModel>(_ui.Overlay.Dialog);
        var form = Assert.IsType<NewRepositoryForm>(dialog.Body);
        form.FolderName = "ledger";
        form.SubmitCommand.Execute(null); // Enter in the box
        await run;

        Assert.Equal([(Ledger, "main")], _ui.H.Create.InitCalls);
        Assert.Equal(Ledger, _ui.Bar.ActiveRoot);
        Assert.Equal(Ledger, _ui.Bar.Recents[0]);
        Assert.Equal("Created ledger · make a first commit", _ui.State.Message);
    }

    [Fact]
    public async Task The_palette_lists_new_repository()
    {
        await StartAsync();
        _ui.Palette.IsOpen = true;

        _ui.Palette.Filter = "init";

        Assert.Equal("New repository…", _ui.Palette.Rows[0].Label);
    }
}
