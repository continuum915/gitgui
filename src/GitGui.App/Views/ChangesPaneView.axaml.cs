using Avalonia.Controls;
using Avalonia.Threading;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

public partial class ChangesPaneView : UserControl
{
    private CommitViewModel? _commit;

    public ChangesPaneView()
    {
        InitializeComponent();

        // Ctrl+Enter commits from the composer; on macOS that is Cmd+Enter.
        AttachedToVisualTree += (_, _) =>
        {
            PlatformKeys.Adapt(SummaryBox);
            PlatformKeys.Adapt(DescriptionBox);
        };

        // The palette's "Commit…" puts the cursor in the summary (after the palette has closed and given focus back).
        DataContextChanged += (_, _) =>
        {
            if (_commit is not null)
            {
                _commit.FocusRequested -= OnFocusRequested;
            }

            _commit = (DataContext as WorkspaceViewModel)?.Commit;
            if (_commit is not null)
            {
                _commit.FocusRequested += OnFocusRequested;
            }
        };
    }

    private void OnFocusRequested(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() => SummaryBox.Focus(), DispatcherPriority.Input);
}
