#:package SkiaSharp@3.119.4
#:property PublishAot=false

// Draws the GitGui app icon ("G-trace": a G drawn as one stroke that ends in a commit) and writes
// src/GitGui.App/Assets/gitgui.ico (PNG entries, 16-256 px) plus gitgui.png (256 px) beside it.
// Run from the repository root: dotnet run tools/icon/make-icon.cs
// The design lives in 64-unit space; sizes of 24 px and below use a bolder, simpler variant that stays sharp.
// The title bar draws that small variant as vectors (src/GitGui.App/Views/MainWindow.axaml, "App icon"): keep the two in step.

using SkiaSharp;

var assets = Path.Combine("src", "GitGui.App", "Assets");
Directory.CreateDirectory(assets);

int[] sizes = [16, 20, 24, 32, 40, 48, 64, 256];
var pngs = sizes.Select(size => (Size: size, Png: Render(size))).ToList();

File.WriteAllBytes(Path.Combine(assets, "gitgui.png"), pngs.Single(p => p.Size == 256).Png);
File.WriteAllBytes(Path.Combine(assets, "gitgui.ico"), PackIco(pngs));
Console.WriteLine($"Wrote {assets}{Path.DirectorySeparatorChar}gitgui.ico ({string.Join(", ", sizes)} px) and gitgui.png.");

if (args.Length > 0)
{
    File.WriteAllBytes(args[0], Preview(sizes));
    Console.WriteLine($"Wrote preview {args[0]}.");
}

static byte[] Render(int size)
{
    using var surface = SKSurface.Create(new SKImageInfo(size, size, SKColorType.Rgba8888, SKAlphaType.Premul));
    Draw(surface.Canvas, size);
    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}

static void Draw(SKCanvas canvas, int size)
{
    var small = size <= 24;
    canvas.Clear(SKColors.Transparent);
    canvas.Scale(size / 64f);

    // Tile: dark teal, top to bottom. Small sizes use more of the square so the tile keeps its weight.
    var tile = small ? new SKRect(0.5f, 0.5f, 63.5f, 63.5f) : new SKRect(2, 2, 62, 62);
    using (var fill = new SKPaint { IsAntialias = true })
    {
        fill.Shader = SKShader.CreateLinearGradient(
            new SKPoint(0, tile.Top), new SKPoint(0, tile.Bottom),
            [SKColor.Parse("#173B37"), SKColor.Parse("#0C2220")], SKShaderTileMode.Clamp);
        canvas.DrawRoundRect(tile, small ? 12 : 14, small ? 12 : 14, fill);
    }

    var teal = SKColor.Parse("#4FB3A9");
    var mint = SKColor.Parse("#8FE0D6");
    var ink = SKColor.Parse("#0C2220");

    // The G: from the upper right, counter-clockwise round to the right, then the bar in to the commit.
    var radius = small ? 17f : 16f;
    var start = new SKPoint(32 + radius * MathF.Cos(-MathF.PI / 4), 32 + radius * MathF.Sin(-MathF.PI / 4));
    using var g = new SKPath();
    g.MoveTo(start);
    g.ArcTo(radius, radius, 0, SKPathArcSize.Large, SKPathDirection.CounterClockwise, 32 + radius, 32);
    g.LineTo(small ? 34 : 35, 32);

    using (var stroke = new SKPaint
    {
        IsAntialias = true, Style = SKPaintStyle.Stroke, Color = teal,
        StrokeWidth = small ? 8 : 6, StrokeCap = SKStrokeCap.Round, StrokeJoin = SKStrokeJoin.Round
    })
    {
        canvas.DrawPath(g, stroke);
    }

    using var dot = new SKPaint { IsAntialias = true };
    if (small)
    {
        // A ring would blur at this size: the commit is a solid mint dot, and the start dot is left out.
        dot.Color = mint;
        canvas.DrawCircle(32, 32, 7, dot);
        return;
    }

    dot.Color = ink;
    canvas.DrawCircle(32, 32, 5.5f, dot);
    using (var ring = new SKPaint { IsAntialias = true, Style = SKPaintStyle.Stroke, Color = mint, StrokeWidth = 3.5f })
    {
        canvas.DrawCircle(32, 32, 5.5f, ring);
    }

    dot.Color = mint;
    canvas.DrawCircle(start, 3.6f, dot);
}

// ICO with PNG-compressed entries (supported by Windows since Vista). A width or height of 256 is stored as 0.
static byte[] PackIco(IReadOnlyList<(int Size, byte[] Png)> entries)
{
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    writer.Write((ushort)0);
    writer.Write((ushort)1);
    writer.Write((ushort)entries.Count);

    var offset = 6 + 16 * entries.Count;
    foreach (var (size, png) in entries)
    {
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)(size >= 256 ? 0 : size));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((ushort)1);
        writer.Write((ushort)32);
        writer.Write(png.Length);
        writer.Write(offset);
        offset += png.Length;
    }

    foreach (var (_, png) in entries)
    {
        writer.Write(png);
    }

    return stream.ToArray();
}

// Every size at 1:1 on a light and a dark strip, then the small sizes enlarged 4x to check their pixels.
static byte[] Preview(int[] sizes)
{
    const int gap = 16;
    var shown = sizes.Where(s => s <= 64).ToArray();
    var stripWidth = gap + shown.Sum(s => s + gap);
    var zoomed = shown.Where(s => s <= 32).ToArray();
    var zoomWidth = gap + zoomed.Sum(s => s * 4 + gap);
    var width = Math.Max(stripWidth, zoomWidth) + 256 + gap;
    var height = gap + 64 + gap + 64 + gap + 32 * 4 + gap;

    using var surface = SKSurface.Create(new SKImageInfo(width, Math.Max(height, 256 + 2 * gap)));
    var canvas = surface.Canvas;
    canvas.Clear(SKColor.Parse("#EEF1F0"));
    using (var dark = new SKPaint { Color = SKColor.Parse("#1E2221") })
    {
        canvas.DrawRect(0, gap + 64 + gap / 2, width, 64 + gap, dark);
    }

    foreach (var (row, top) in new[] { (0, gap), (1, gap + 64 + gap) })
    {
        var x = gap;
        foreach (var size in shown)
        {
            using var icon = SKImage.FromEncodedData(Render(size));
            canvas.DrawImage(icon, x, top + 64 - size);
            x += size + gap;
        }
    }

    var zx = gap;
    var zy = gap + 64 + gap + 64 + gap;
    foreach (var size in zoomed)
    {
        using var icon = SKImage.FromEncodedData(Render(size));
        canvas.DrawImage(icon, SKRect.Create(zx, zy, size * 4, size * 4), new SKSamplingOptions(SKFilterMode.Nearest));
        zx += size * 4 + gap;
    }

    using (var big = SKImage.FromEncodedData(Render(256)))
    {
        canvas.DrawImage(big, width - 256 - gap, gap);
    }

    using var image = surface.Snapshot();
    using var data = image.Encode(SKEncodedImageFormat.Png, 100);
    return data.ToArray();
}
