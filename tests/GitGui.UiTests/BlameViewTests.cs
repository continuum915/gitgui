using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using GitGui.App.ViewModels;
using GitGui.Domain.App;
using GitGui.Domain.Git;
using GitGui.UiTests.Support;
using GitGui.UnitTests.Support;

namespace GitGui.UiTests;

/// <summary>The Blame view in the real window (runs, stripe, uncommitted lines, Blame the parent, limits, Open in History), Dark and Light.</summary>
public sealed class BlameViewTests
{
    private const string Path = FileHistoryTests.Path;

    public static TheoryData<string> Themes => new() { "Dark", "Light" };

    private static ThemeVariant Theme(string name) => name == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light;

    private static readonly string Merge = FakeFileHistory.Id(1);
    private static readonly string Validate = FakeFileHistory.Id(2);
    private static readonly string Move = FakeFileHistory.Id(6);
    private static readonly string Frozen = FakeFileHistory.Id(20);
    private static readonly string Add = FakeFileHistory.Id(45);

    private static BlameCommit Commit(string id, string summary, string author, int daysAgo, string? previous, string path = Path) =>
        new(id, author, DateTimeOffset.Now.AddDays(-daysAgo), summary, path)
        {
            PreviousId = previous,
            PreviousPath = previous is null ? null : "src/Ledger/AccountService.cs",
            IsBoundary = previous is null
        };

    private static readonly BlameCommit[] Commits =
    [
        Commit(Validate, "Validate daily transfer limit per account", "Mara Okafor", 2, Move),
        Commit(Move, "Move AccountService into Accounts", "Priya Raman", 6, Frozen),
        Commit(Frozen, "Reject transfers from frozen accounts", "Sam Chen", 14, Add, "src/Ledger/AccountService.cs"),
        Commit(Add, "Add AccountService", "Mara Okafor", 30, null, "src/Ledger/AccountService.cs"),
        Commit(BlameCommit.UncommittedId, "Version of AccountService.cs", "Not Committed Yet", 0, Validate)
    ];

    private static readonly (string, string)[] Lines =
    [
        (Add, "namespace Ledger.Accounts;"),
        (Move, ""),
        (Add, "public sealed class AccountService"),
        (Add, "{"),
        (Frozen, "    private readonly IAccountStore _accounts;"),
        (Validate, "    private readonly ITransferLimitPolicy _limits;"),
        (Add, ""),
        (Add, "    public async Task<Result<Transfer>> TransferAsync(TransferRequest request, CancellationToken ct)"),
        (Add, "    {"),
        (Frozen, "        var source = await _accounts.GetAsync(request.SourceId, ct)"),
        (Frozen, "            ?? throw new AccountNotFoundException(request.SourceId);"),
        (Validate, "        // Daily limits are evaluated before we open the transaction."),
        (Validate, "        var limit = await _limits.EvaluateAsync(source, request.Amount, ct);"),
        (Validate, "        if (!limit.Allowed)"),
        (Validate, "            return Result.Fail<Transfer>(limit.Reason);"),
        (Add, "        return await CommitAsync(source, request, ct);"),
        (Add, "    }"),
        (Add, "}")
    ];

    internal static async Task<UiDriver> StartAsync(Action<FakeFileHistory>? arrange = null)
    {
        var ui = await UiDriver.StartAsync(SampleRepository.Arrange);
        var fake = ui.Ui.H.FileHistory;
        FileHistoryTests.ArrangeHistory(fake);
        fake.Blames[(Validate, Path)] = FakeFileHistory.Blame(Commits, Lines);
        fake.Blames[(Move, "src/Ledger/AccountService.cs")] = FakeFileHistory.Blame(Commits, [.. Lines.Where(line => line.Item1 != Validate)]);
        var working = Lines.ToList();
        working.Insert(13, (BlameCommit.UncommittedId, "        Audit(source, request);"));
        fake.Blames[(null, Path)] = FakeFileHistory.Blame(Commits, [.. working]);
        arrange?.Invoke(fake);
        await ui.UntilAsync(() => ui.Ui.Changes.Staged.Count == SampleRepository.StagedCount);
        ui.Ui.Workspace.File.OpenCommand.Execute(new FileHistoryRequest(Path, FileHistoryStart.Head, FileHistoryView.Blame));
        await ui.UntilAsync(() => !ui.Ui.FileHistory.Reader.IsLoading && ui.Ui.FileHistory.Rows.Count > 0 && !ui.Ui.Blame.IsLoading);
        await ui.SettleAsync();
        return ui;
    }

    internal static async Task SelectAsync(UiDriver ui, int row)
    {
        ui.Ui.FileHistory.SelectedRow = ui.Ui.FileHistory.Rows[row];
        await ui.UntilAsync(() => !ui.Ui.Blame.IsLoading && (ui.Ui.Blame.Rows.Count > 0 || ui.Ui.Blame.Message is not null));
        await ui.SettleAsync();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task A_commits_blame_shows_runs_and_the_age_stripe(string theme)
    {
        using var ui = await StartAsync();
        await SelectAsync(ui, 2);

        Assert.True(ui.Find<ItemsControl>("Blame").IsEffectivelyVisible);
        Assert.DoesNotContain(ui.FindAll<ItemsControl>("Diff"), control => control.IsEffectivelyVisible);
        Assert.True(ui.Find<ToggleButton>("Show the blame").IsChecked);
        Assert.Contains(Validate[..7], ui.Find<TextBlock>("Blamed revision").Inlines!.Text, StringComparison.Ordinal);
        ui.Ui.Blame.Highlight(Frozen);
        await ui.SettleAsync();
        ui.Render("blame-commit", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task The_working_file_marks_lines_not_committed_yet(string theme)
    {
        using var ui = await StartAsync();

        Assert.Equal("the working file", ui.Ui.Blame.Revision);
        Assert.StartsWith("Read at", ui.Find<TextBlock>("Blame read at").Text, StringComparison.Ordinal);
        Assert.NotNull(ui.Find<Button>("Blame commit Not committed yet at line 14"));
        ui.Render("blame-working-file", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Blame_the_parent_shows_the_trail_and_back_returns(string theme)
    {
        using var ui = await StartAsync();
        await SelectAsync(ui, 2);
        var run = ui.Ui.Blame.Rows[5];

        run.Actions!.BlameParentCommand.Execute(run);
        await ui.UntilAsync(() => ui.Ui.Blame.CanGoBack && !ui.Ui.Blame.IsLoading);
        await ui.SettleAsync();

        Assert.Equal($"{Validate[..7]} › {Validate[..7]}^", ui.Find<TextBlock>("Blame trail").Text);
        ui.Render("blame-parent", Theme(theme));

        await ui.ClickAsync("Back to the newer blame");
        await ui.UntilAsync(() => !ui.Ui.Blame.CanGoBack && !ui.Ui.Blame.IsLoading);
        BindingErrors.AssertNone();
    }

    [AvaloniaFact]
    public async Task Shift_f10_on_a_run_opens_its_menu()
    {
        using var ui = await StartAsync();
        await SelectAsync(ui, 2);

        var hash = ui.Find<Button>($"Blame commit {Validate[..7]} at line 6");
        hash.Focus();
        await ui.PressAsync(Key.F10, RawInputModifiers.Shift);

        var gutter = (hash.Parent as Control)?.Parent as Border;
        Assert.True(gutter!.ContextMenu!.IsOpen);
        ui.Render("blame-menu", ThemeVariant.Dark);
        gutter.ContextMenu.Close();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Limits_and_refusals_are_shown_in_the_pane(string theme)
    {
        using var ui = await StartAsync(fake =>
        {
            fake.Blames[(Merge, Path)] = BlameFile.Binary;
            fake.Blames[(Move, Path)] = BlameFile.TooLarge(25_000);
        });

        await SelectAsync(ui, 1);
        Assert.Equal(BlameText.Binary, ui.Find<TextBlock>("Blame message").Text);

        await SelectAsync(ui, 3);
        Assert.Equal("This file is too large to blame here (25,000 lines).", ui.Find<TextBlock>("Blame message").Text);

        await SelectAsync(ui, 4);
        Assert.Equal($"src/Ledger/AccountService.cs isn't in {Frozen[..7]}.", ui.Find<TextBlock>("Blame message").Text);
        ui.Render("blame-missing", Theme(theme));

        ui.Ui.H.FileHistory.BlameFailure = new GitCommandException("Git could not blame this file.", new GitCommandResult(128, string.Empty, "fatal: could not open object name list: .git-blame-ignore-revs"));
        await SelectAsync(ui, 5);
        Assert.Equal(BlameText.Refused, ui.Find<TextBlock>("Blame message").Text);
        Assert.Contains("could not open object name list", ui.Find<SelectableTextBlock>("Blame details").Text, StringComparison.Ordinal);
        ui.Render("blame-refused", Theme(theme));
        BindingErrors.AssertNone();
    }

    [AvaloniaTheory]
    [MemberData(nameof(Themes))]
    public async Task Open_in_history_selects_the_commit_or_warns_and_stays(string theme)
    {
        using var ui = await StartAsync();
        await SelectAsync(ui, 2);
        ui.Ui.FileHistory.RequestReveal(ui.Git.Log[2].Id);
        await ui.UntilAsync(() => ui.Ui.History.SelectedCommit?.Summary.Id == ui.Git.Log[2].Id);
        Assert.True(ui.Ui.Workspace.IsHistory);

        await ui.PressAsync(Key.D4, RawInputModifiers.Control);
        await ui.ClickAsync("Open commit");
        await ui.UntilAsync(() => ui.Ui.Workspace.IsFile && ui.Ui.State.Message?.Contains("not in the first", StringComparison.Ordinal) == true);
        await ui.SettleAsync();

        Assert.Equal($"{Validate[..7]} is not in the first 2,000 commits of {SampleRepository.Branch}.", ui.Ui.State.Message);
        ui.Render("blame-open-in-history-missing", Theme(theme));
        BindingErrors.AssertNone();
    }
}
