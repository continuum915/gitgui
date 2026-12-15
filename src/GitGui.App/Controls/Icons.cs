using System.Globalization;
using Avalonia.Media;

namespace GitGui.App.Controls;

/// <summary>
/// The mockup's 16×16 stroke icon set, converted from its SVG fragments.
/// Circles and rects are expanded into path segments so everything parses as Avalonia path markup.
/// </summary>
public static class Icons
{
    static string C(double cx, double cy, double r) =>
        F($"M{cx - r},{cy} a{r},{r} 0 1 0 {2 * r},0 a{r},{r} 0 1 0 {-2 * r},0 Z ");

    static string R(double x, double y, double w, double h) =>
        F($"M{x},{y} h{w} v{h} h{-w} Z ");

    static string F(FormattableString s) => s.ToString(CultureInfo.InvariantCulture);

    static Geometry G(string data) => Geometry.Parse(data);

    public static Geometry Branch { get; } = G(C(5, 3.5, 1.5) + C(5, 12.5, 1.5) + C(11, 4.5, 1.5) + "M5 5 V11 M11 6 C11 9.5 5 8.5 5 11");
    public static Geometry Commit { get; } = G(C(8, 8, 2.5) + "M1.5 8 H5.5 M10.5 8 H14.5");
    public static Geometry Up { get; } = G("M8 13 V3 M4 7 L8 3 L12 7");
    public static Geometry Down { get; } = G("M8 3 V13 M4 9 L8 13 L12 9");
    public static Geometry Fetch { get; } = G("M13 8 A5 5 0 1 1 11.5 4.4 M13 2.5 V5.5 H10");
    public static Geometry Stash { get; } = G(R(2.5, 3, 11, 3) + "M3.5 6 V12.5 H12.5 V6 M6.5 9 H9.5");
    public static Geometry Changes { get; } = G("M4 2.5 H9 L12 5.5 V13.5 H4 Z M8 7 V11 M6 9 H10");
    public static Geometry History { get; } = G(C(8, 8, 5.5) + "M8 5 V8 L10 9.5");
    public static Geometry Blame { get; } = G("M2.5 3.5 V12.5 M5 4 H8 M5 8 H6.5 M5 12 H8 M10 4 H13.5 M10 8 H13.5 M10 12 H12.5");
    public static Geometry Tag { get; } = G("M2.5 2.5 H7.5 L13.5 8.5 L8.5 13.5 L2.5 7.5 Z" + C(5.5, 5.5, 0.8));
    public static Geometry Remote { get; } = G("M4.5 12.5 A3 3 0 0 1 4.2 6.5 A4 4 0 0 1 11.8 7.5 A2.5 2.5 0 0 1 12 12.5 Z");
    public static Geometry Search { get; } = G(C(7, 7, 4) + "M10 10 L13.5 13.5");
    public static Geometry ChevronDown { get; } = G("M4 6 L8 10 L12 6");
    public static Geometry ChevronRight { get; } = G("M6 4 L10 8 L6 12");
    public static Geometry Plus { get; } = G("M8 3.5 V12.5 M3.5 8 H12.5");
    public static Geometry Minus { get; } = G("M3.5 8 H12.5");
    public static Geometry Check { get; } = G("M3 8.5 L6 11.5 L13 4.5");
    public static Geometry Undo { get; } = G("M5 6 H10 A3 3 0 0 1 10 12 H6 M5 6 L7.5 3.5 M5 6 L7.5 8.5");
    public static Geometry PullRequest { get; } = G(C(4.5, 3.5, 1.5) + C(4.5, 12.5, 1.5) + C(11.5, 12.5, 1.5) + "M4.5 5 V11 M11.5 11 V6.5 A2 2 0 0 0 9.5 4.5 H7 M8.5 3 L7 4.5 L8.5 6");
    public static Geometry Sidebar { get; } = G(R(2, 3, 12, 10) + "M6 3 V13");
    /// <summary>A flat list (the Changes pane's list view).</summary>
    public static Geometry ListView { get; } = G("M2.5 4 H13.5 M2.5 8 H13.5 M2.5 12 H13.5");
    /// <summary>An indented outline (the Changes pane's folder tree).</summary>
    public static Geometry TreeView { get; } = G("M2.5 3.5 H8 M4.5 3.5 V12 M4.5 8 H13.5 M4.5 12 H13.5");
    public static Geometry Close { get; } = G("M4.5 4.5 L11.5 11.5 M11.5 4.5 L4.5 11.5");
    public static Geometry Folder { get; } =G("M2 4 H6 L7.2 5.2 H14 V12.5 H2 Z");
    public static Geometry Terminal { get; } = G(R(2, 3, 12, 10) + "M4.5 6 L6.5 8 L4.5 10 M8 10 H11");
    public static Geometry Worktree { get; } = G("M2 4 H6 L7.2 5.2 H14 V12.5 H2 Z M5 8.5 H11 M8 8.5 V11");
    public static Geometry Warning { get; } = G("M8 2.5 L14 13 H2 Z M8 6.5 V9.5 M8 11.2 V11.3");
    public static Geometry Compare { get; } = G(R(2, 3, 5, 10) + R(9, 3, 5, 10));
    public static Geometry Merge { get; } = G(C(4.5, 3.5, 1.5) + C(4.5, 12.5, 1.5) + C(11.5, 8, 1.5) + "M4.5 5 V11 M4.5 5 C4.5 7.5 7.5 8 10 8");
    public static Geometry Rebase { get; } = G(C(4.5, 3.5, 1.5) + C(4.5, 12.5, 1.5) + "M4.5 5 V11 M9 4 H13 M9 8 H13 M9 12 H13");
    public static Geometry CherryPick { get; } = G(C(4.5, 11.5, 2.2) + C(11, 12, 2.2) + "M4.5 9.3 C5 6 7 4 9.5 2.5 M11 9.8 C11 6.5 10.2 4.5 9.5 2.5 M9.5 2.5 C10.5 1.8 12.5 1.8 13.5 3");
    public static Geometry Trash { get; } = G("M3 4.5 H13 M6.5 4.5 V3 H9.5 V4.5 M4.5 4.5 L5.2 13 H10.8 L11.5 4.5");
    public static Geometry Info { get; } = G(C(8, 8, 5.5) + "M8 7.5 V11 M8 5.2 V5.3");
    public static Geometry Edit { get; } = G("M10.5 3 L13 5.5 L6 12.5 H3.5 V10 Z M9 4.5 L11.5 7");
    public static Geometry Command { get; } = G("M5 5 L8 8 L5 11 M9 11 H12");
    public static Geometry Refresh { get; } = G("M12.5 6 A5 5 0 0 0 3.2 6.5 M3.5 10 A5 5 0 0 0 12.8 9.5 M12.5 2.5 V6 H9 M3.5 13.5 V10 H7");
    /// <summary>A person: who the repository commits and pushes as (repository identity).</summary>
    public static Geometry Identity { get; } = G(C(8, 5.5, 2.5) + "M3 13.5 C3 10.5 5.2 9 8 9 C10.8 9 13 10.5 13 13.5");
    public static Geometry Settings { get; } = G(C(8, 8, 2) + "M8 1.5 V3.5 M8 12.5 V14.5 M1.5 8 H3.5 M12.5 8 H14.5 M3.4 3.4 L4.8 4.8 M11.2 11.2 L12.6 12.6 M3.4 12.6 L4.8 11.2 M11.2 4.8 L12.6 3.4" + C(8, 8, 4.5));
    /// <summary>Double chevron left: collapse a pane to a rail.</summary>
    public static Geometry CollapseLeft { get; } = G("M8.5 4 L4.5 8 L8.5 12 M12.5 4 L8.5 8 L12.5 12");

    /// <summary>Double chevron right: expand a rail to its pane.</summary>
    public static Geometry ExpandRight { get; } = G("M3.5 4 L7.5 8 L3.5 12 M7.5 4 L11.5 8 L7.5 12");

    /// <summary>Three dots: more actions.</summary>
    public static Geometry More { get; } = G(C(3.5, 8, 0.6) + C(8, 8, 0.6) + C(12.5, 8, 0.6));
}
