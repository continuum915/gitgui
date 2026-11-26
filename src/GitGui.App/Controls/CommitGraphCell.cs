using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using GitGui.App.Graph;

namespace GitGui.App.Controls;

/// <summary>
/// Draws one history row's piece of the lane graph (<see cref="GraphRow"/>). Lanes are 9 px apart; lanes past the
/// cell's width are clipped. Colours come from the theme (Accent, Ren, Mod), and the dot is filled when the commit has
/// refs. Pens and curve geometry are cached, so scrolling a long history does not allocate per row.
/// </summary>
public sealed class CommitGraphCell : Control
{
    public static readonly StyledProperty<GraphRow?> RowProperty =
        AvaloniaProperty.Register<CommitGraphCell, GraphRow?>(nameof(Row));

    public static readonly StyledProperty<bool> FilledProperty =
        AvaloniaProperty.Register<CommitGraphCell, bool>(nameof(Filled));

    private const double LaneWidth = 9;
    private const double FirstLane = 7;
    private const double DotRadius = 3.5;

    private static readonly string[] BrushKeys = ["AccentBrush", "RenBrush", "ModBrush"];
    private static readonly ConditionalWeakTable<IBrush, Pen> Pens = new();
    private static readonly Dictionary<(int From, int To, bool Top, double Height), Geometry> Curves = new();

    static CommitGraphCell()
    {
        AffectsRender<CommitGraphCell>(RowProperty, FilledProperty);
    }

    public CommitGraphCell()
    {
        ClipToBounds = true;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public GraphRow? Row
    {
        get => GetValue(RowProperty);
        set => SetValue(RowProperty, value);
    }

    public bool Filled
    {
        get => GetValue(FilledProperty);
        set => SetValue(FilledProperty, value);
    }

    public static double X(int lane) => FirstLane + (lane * LaneWidth);

    public override void Render(DrawingContext context)
    {
        if (Row is not { } row)
        {
            return;
        }

        var height = Bounds.Height;
        foreach (var edge in row.Top)
        {
            DrawEdge(context, edge, top: true, height);
        }

        foreach (var edge in row.Bottom)
        {
            DrawEdge(context, edge, top: false, height);
        }

        var brush = Brush(row.Color);
        var centre = new Point(X(row.Column), height / 2);
        context.DrawEllipse(Filled ? brush : Background(), PenFor(brush), centre, DotRadius, DotRadius);
    }

    private void DrawEdge(DrawingContext context, GraphEdge edge, bool top, double height)
    {
        var pen = PenFor(Brush(edge.Color));
        if (edge.From == edge.To)
        {
            var x = X(edge.From);
            context.DrawLine(pen, new Point(x, top ? 0 : height / 2), new Point(x, top ? height / 2 : height));
        }
        else
        {
            context.DrawGeometry(null, pen, Curve(edge.From, edge.To, top, height));
        }
    }

    // A smooth S from one lane to another over half a row; shared by every row of the same height.
    private static Geometry Curve(int from, int to, bool top, double height)
    {
        var key = (from, to, top, height);
        if (!Curves.TryGetValue(key, out var geometry))
        {
            var y0 = top ? 0 : height / 2;
            var y1 = top ? height / 2 : height;
            var middle = (y0 + y1) / 2;
            var stream = new StreamGeometry();
            using (var draw = stream.Open())
            {
                draw.BeginFigure(new Point(X(from), y0), false);
                draw.CubicBezierTo(new Point(X(from), middle), new Point(X(to), middle), new Point(X(to), y1));
                draw.EndFigure(false);
            }

            Curves[key] = geometry = stream;
        }

        return geometry;
    }

    private IBrush Brush(int color) =>
        this.TryFindResource(BrushKeys[color % BrushKeys.Length], ActualThemeVariant, out var value) && value is IBrush brush
            ? brush
            : Brushes.Gray;

    // A hollow dot is filled with the page colour so the line behind it does not show through.
    private IBrush Background() =>
        this.TryFindResource("Surface1Brush", ActualThemeVariant, out var value) && value is IBrush brush ? brush : Brushes.Transparent;

    private static Pen PenFor(IBrush brush) => Pens.GetValue(brush, key => new Pen(key, 1.5));
}
