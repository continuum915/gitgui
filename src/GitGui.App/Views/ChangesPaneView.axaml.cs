using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

public partial class ChangesPaneView : UserControl
{
    private CommitViewModel? _commit;

    public ChangesPaneView()
    {
        InitializeComponent();
        KeepRows(StagedRows, ChangeSection.Staged);
        KeepRows(WorkingRows, ChangeSection.Working);
        StagedRows.AddHandler(KeyDownEvent, OnRowsKeyDown, RoutingStrategies.Tunnel);
        WorkingRows.AddHandler(KeyDownEvent, OnRowsKeyDown, RoutingStrategies.Tunnel);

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

    // Left closes and Right opens the selected folder row. The list would otherwise take the arrow keys itself (and
    // drop its selection), so they are caught on the way down; on a file row the list keeps them.
    private void OnRowsKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right && e.KeyModifiers == KeyModifiers.None
            && DataContext is WorkspaceViewModel { Changes: var changes } && changes.Selection.Folder is { } folder)
        {
            (e.Key == Key.Left ? changes.Options.CollapseCommand : changes.Options.ExpandCommand).Execute(folder);
            e.Handled = true;
        }
    }

    // Shift and Ctrl clicks select more rows; the list binds only the primary row, so the rest are reported here.
    // Opening or closing a folder, staging, or a refresh replaces the rows, and with them the selected and focused row.
    // A folder row selected again while the rows change can be dropped by the list (files are not), so once the new rows
    // are shown the selection is put back, the other selected rows with it. When the list had the keyboard and nothing
    // else took it, the selected row gets it back so the arrow keys keep working.
    private void KeepRows(ListBox list, ChangeSection section)
    {
        var focused = false;
        list.SelectionChanged += (_, _) => Selection?.Report(section, [.. list.SelectedItems!.Cast<object>()]);
        list.GotFocus += (_, _) => focused = true;
        list.LostFocus += (_, _) => Dispatcher.UIThread.Post(() => focused = list.IsKeyboardFocusWithin || FocusIsGone(list), DispatcherPriority.Input);
        list.PropertyChanged += (_, e) =>
        {
            if (e.Property != ItemsControl.ItemsSourceProperty)
            {
                return;
            }

            Dispatcher.UIThread.Post(
                () =>
                {
                    if (Selection is { } selection && (section == ChangeSection.Staged ? selection.StagedRow : selection.WorkingRow) is { } primary
                        && list.Items.Contains(primary))
                    {
                        Restore(list, primary, selection.Rows(section));
                    }

                    if (focused && FocusIsGone(list))
                    {
                        (list.ContainerFromItem(list.SelectedItem ?? new object()) ?? (Control)list).Focus();
                    }
                },
                DispatcherPriority.Background);
        };
    }

    private ChangeSelectionViewModel? Selection => (DataContext as WorkspaceViewModel)?.Changes.Selection;

    // Setting the primary row clears the others, so it goes first; the rest are added to it.
    private static void Restore(ListBox list, object primary, IReadOnlyList<object> rows)
    {
        if (!ReferenceEquals(list.SelectedItem, primary))
        {
            list.SelectedItem = primary;
        }

        foreach (var row in rows.Where(row => !list.SelectedItems!.Contains(row) && list.Items.Contains(row)).ToArray())
        {
            list.SelectedItems!.Add(row);
        }
    }

    private static bool FocusIsGone(Visual list) =>
        TopLevel.GetTopLevel(list)?.FocusManager?.GetFocusedElement() is not Visual focused || TopLevel.GetTopLevel(focused) is null;
}
