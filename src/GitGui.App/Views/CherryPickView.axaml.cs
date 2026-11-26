using Avalonia.Controls;
using Avalonia.Threading;

namespace GitGui.App.Views;

/// <summary>Cherry-pick dialog plumbing only: the branch filter has focus when the dialog opens.</summary>
public partial class CherryPickView : UserControl
{
    public CherryPickView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => BranchFilter.Focus(), DispatcherPriority.Background);
    }
}
