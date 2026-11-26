using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using GitGui.App.ViewModels;

namespace GitGui.App.Views;

public partial class DiffView : UserControl
{
    private DiffViewModel? _model;
    private bool _extend;

    public DiffView()
    {
        InitializeComponent();
        Scroller.ScrollChanged += (_, _) => PinHunkHeaders();
        DiffRows.AddHandler(PointerPressedEvent, (_, e) => _extend = e.KeyModifiers.HasFlag(KeyModifiers.Shift), RoutingStrategies.Tunnel, handledEventsToo: true);
        DiffRows.AddHandler(Button.ClickEvent, OnPick);
    }

    // A line's tick box: Shift+click ticks the range from the last line clicked.
    private void OnPick(object? sender, RoutedEventArgs e)
    {
        if (e.Source is Button { Classes: var classes, DataContext: DiffLineViewModel line } && classes.Contains("pick") && _model is not null)
        {
            _model.Hunks.Toggle(line, _extend);
            _extend = false;
            e.Handled = true;
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_model is not null)
        {
            _model.PropertyChanged -= OnModelChanged;
        }

        _model = DataContext as DiffViewModel;
        if (_model is not null)
        {
            _model.PropertyChanged += OnModelChanged;
        }
    }

    // After a hunk is staged, the reloaded diff scrolls to the hunk now in its place (the rows are virtualized).
    private void OnModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(DiffViewModel.ScrollTarget) && _model?.ScrollTarget is { } target)
        {
            var index = _model.Rows.ToList().IndexOf(target);
            if (index >= 0)
            {
                DiffRows.ScrollIntoView(index);
            }
        }
    }

    // Hunk headers stay at the left edge while long lines scroll sideways: their content moves with the offset.
    // ScrollChanged also fires when vertical scrolling realizes new rows, so recycled hunk rows are kept in place too.
    private void PinHunkHeaders()
    {
        foreach (var container in DiffRows.GetRealizedContainers())
        {
            Pin(container);
        }
    }

    private void Pin(Control container)
    {
        var offset = Scroller.Offset.X;
        foreach (var content in container.GetVisualDescendants().OfType<StackPanel>().Where(panel => panel.Classes.Contains("hunk-content")))
        {
            content.RenderTransform = offset == 0 ? null : new TranslateTransform(offset, 0);
        }
    }
}
