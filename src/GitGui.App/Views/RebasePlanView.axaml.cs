using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

/// <summary>
/// Plan editor plumbing only: dragging a row by its grip to reorder (the form does the move), and focusing the plan
/// list when the editor opens so its keys work at once.
/// </summary>
public partial class RebasePlanView : UserControl
{
    private RebasePlanRowViewModel? _dragged;

    public RebasePlanView()
    {
        InitializeComponent();
        AttachedToVisualTree += (_, _) => FocusPlan();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is RebasePlanForm form)
            {
                form.MovedRow += (_, _) => FocusPlan(afterMove: true);
                form.PropertyChanged += (_, e) =>
                {
                    if (e.PropertyName == nameof(RebasePlanForm.IsLoading) && !form.IsLoading)
                    {
                        FocusPlan();
                    }
                };
            }
        };
    }

    // The rows arrive after the dialog opens; focus the selected row once its container exists, so the keys work at once.
    // Reword… opens with the cursor in the message instead; a keyboard move keeps it on the list.
    private void FocusPlan(bool afterMove = false) => Dispatcher.UIThread.Post(
        () => (!afterMove && DataContext is RebasePlanForm { FocusesMessage: true } ? MessageBox : PlanList.ContainerFromItem(PlanList.SelectedItem ?? new object()) ?? (Control)PlanList).Focus(),
        DispatcherPriority.Background);

    private void Grip_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (sender is Control { DataContext: RebasePlanRowViewModel row } grip)
        {
            _dragged = row;
            e.Pointer.Capture(grip);
        }
    }

    private void Grip_OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var dragged = _dragged;
        _dragged = null;
        e.Pointer.Capture(null);
        if (dragged is null || DataContext is not RebasePlanForm form)
        {
            return;
        }

        var target = PlanList.GetVisualsAt(e.GetPosition(PlanList))
            .SelectMany(visual => visual.GetSelfAndVisualAncestors())
            .OfType<Control>()
            .Select(control => control.DataContext)
            .OfType<RebasePlanRowViewModel>()
            .FirstOrDefault();
        if (target is not null && !ReferenceEquals(target, dragged))
        {
            form.Rows.MoveTo(dragged, form.Rows.Rows.IndexOf(target));
            form.Selection.Row = dragged;
        }
    }
}
