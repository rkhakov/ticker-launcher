#:property TargetFramework=net10.0-windows
#:property UseWPF=true
#:property Nullable=enable
#:property ImplicitUsings=enable
#:property PublishAot=false

// Draws the app icon (a search line with a caret and a group dot on a blue plate) and writes
// assets/app.ico and assets/icon-1024.png.
//   dotnet run tools/make-icon.cs                 writes the assets
//   dotnet run tools/make-icon.cs -- <dir>        also writes preview.png into <dir>
// Sizes up to 48 px snap every edge to whole pixels, so the tray icon stays sharp, and sizes
// below 40 px drop the magnifier and the typed text.

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

int[] icoSizes = [16, 20, 24, 32, 40, 48, 64, 128, 256];
var preview = args.Length > 0 ? args[0] : null;
Exception? failure = null;

var thread = new Thread(() =>
{
    try
    {
        var assets = Path.Combine(FindRoot(), "assets");
        WriteIco(Path.Combine(assets, "app.ico"), icoSizes);
        Save(Render(1024), Path.Combine(assets, "icon-1024.png"));
        Console.WriteLine("wrote assets/app.ico and assets/icon-1024.png");
        if (preview != null)
        {
            Directory.CreateDirectory(preview);
            Save(PreviewSheet(), Path.Combine(preview, "preview.png"));
            Console.WriteLine("wrote " + Path.Combine(preview, "preview.png"));
        }
    }
    catch (Exception ex)
    {
        failure = ex;
    }
});
thread.SetApartmentState(ApartmentState.STA);
thread.Start();
thread.Join();
if (failure != null)
{
    Console.Error.WriteLine(failure);
    return 1;
}

return 0;

static string FindRoot()
{
    var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
    while (dir != null && !File.Exists(Path.Combine(dir.FullName, "TickerLauncher.sln")))
        dir = dir.Parent;
    return dir?.FullName ?? throw new DirectoryNotFoundException("run from inside the repository");
}

static Color Hex(string hex) => (Color)ColorConverter.ConvertFromString(hex);

static SolidColorBrush Solid(string hex)
{
    var brush = new SolidColorBrush(Hex(hex));
    brush.Freeze();
    return brush;
}

// The design on a 64-unit grid: a blue plate (2..62) with a white search line (7..57 x 24..40).
// In the line: a magnifier, typed text and a caret on the left, the green group chip on the right, as in the popup.
static void Draw(DrawingContext dc, int size)
{
    var s = size / 64.0;
    var snap = size <= 48;
    double P(double units) => snap ? Math.Round(units * s, MidpointRounding.AwayFromZero) : units * s;
    double Snap(double pixels) => snap ? Math.Round(pixels, MidpointRounding.AwayFromZero) : pixels;
    var blue = Solid("#0F6CBD");

    // Plate: full bleed at the smallest sizes, where every pixel counts.
    var inset = size <= 20 ? 0 : P(2);
    var plate = new Rect(inset, inset, size - 2 * inset, size - 2 * inset);
    var plateRadius = Math.Max(2.5, 14 * s);
    var plateFill = new LinearGradientBrush(Hex("#1A86DB"), Hex("#0B5CAD"), 90);
    plateFill.Freeze();
    dc.DrawRoundedRectangle(plateFill, null, plate, plateRadius, plateRadius);
    if (size >= 32)
    {
        // A faint hairline just inside the edge keeps the plate crisp on a dark taskbar.
        var edge = new Pen(new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)), Math.Max(1, size / 256.0));
        edge.Freeze();
        var half = edge.Thickness / 2;
        var inner = new Rect(plate.X + half, plate.Y + half, plate.Width - 2 * half, plate.Height - 2 * half);
        dc.DrawRoundedRectangle(null, edge, inner, plateRadius - half, plateRadius - half);
    }

    // Search line.
    double top = P(24), bottom = P(40);
    if (size <= 16)
        (top, bottom) = (5, 11);
    var left = size <= 20 ? Math.Max(2, P(7)) : P(7);
    var right = size - left;
    var line = new Rect(left, top, right - left, bottom - top);
    var lineRadius = line.Height / 2;
    if (size >= 48)
    {
        // Soft shadow: a few widening layers, faintest outside.
        for (var i = 4; i >= 1; i--)
        {
            var spread = i * 0.45 * s;
            var layer = line;
            layer.Inflate(spread, spread);
            layer.Offset(0, 1.6 * s);
            dc.DrawRoundedRectangle(Solid("#0E00143C"), null, layer, lineRadius + spread, lineRadius + spread);
        }
    }

    dc.DrawRoundedRectangle(Brushes.White, null, line, lineRadius, lineRadius);
    var middle = (top + bottom) / 2;
    var green = Solid("#2BB673");

    if (size >= 40)
    {
        // Magnifier, typed text with a thin caret, and the group chip, as in the popup.
        var pen = new Pen(blue, 2.1 * s) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        dc.DrawEllipse(null, pen, new Point(15.5 * s, middle - 0.8 * s), 3.4 * s, 3.4 * s);
        dc.DrawLine(pen, new Point(18.0 * s, middle + 1.7 * s), new Point(20.6 * s, middle + 4.3 * s));

        var textHeight = Math.Max(1, P(3));
        var text = new Rect(P(24), Snap(middle - textHeight / 2), P(33) - P(24), textHeight);
        dc.DrawRoundedRectangle(Solid("#3A4B5E"), null, text, textHeight / 2, textHeight / 2);

        var caretHeight = P(9);
        var caret = new Rect(P(34.4), Snap(middle - caretHeight / 2), Math.Max(1, P(1.8)), caretHeight);
        dc.DrawRoundedRectangle(blue, null, caret, caret.Width / 2, caret.Width / 2);

        var chipHeight = P(8);
        var chip = new Rect(P(40), Snap(middle - chipHeight / 2), P(52) - P(40), chipHeight);
        dc.DrawRoundedRectangle(green, null, chip, 2.5 * s, 2.5 * s);
        return;
    }

    // Below 40 px the magnifier turns to mush: a caret on the left and the group chip on the right.
    if (size <= 16)
    {
        dc.DrawRectangle(blue, null, new Rect(4, 6, 1, 4));
        dc.DrawRectangle(green, null, new Rect(8, 6, 3, 4));
        return;
    }

    var smallCaretHeight = bottom - top - 2 * Math.Max(1, P(4));
    dc.DrawRectangle(blue, null, new Rect(P(14), top + Math.Max(1, P(4)), 1, smallCaretHeight));
    var smallChipHeight = Math.Max(2, P(8));
    var chipRight = right - Math.Max(1, P(6));
    dc.DrawRectangle(green, null, new Rect(chipRight - P(13), Snap(middle - smallChipHeight / 2), P(13), smallChipHeight));
}

static BitmapSource Render(int size)
{
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
        Draw(dc, size);
    var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(visual);
    var straight = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
    straight.Freeze();
    return straight;
}

static byte[] Png(BitmapSource image)
{
    var encoder = new PngBitmapEncoder();
    encoder.Frames.Add(BitmapFrame.Create(image));
    using var stream = new MemoryStream();
    encoder.Save(stream);
    return stream.ToArray();
}

static void Save(BitmapSource image, string path) => File.WriteAllBytes(path, Png(image));

// 32-bit DIB with an AND mask, the classic icon format every Windows API reads.
static byte[] Dib(BitmapSource image)
{
    var size = image.PixelWidth;
    var pixels = new byte[size * size * 4];
    image.CopyPixels(pixels, size * 4, 0);
    var maskStride = (size + 31) / 32 * 4;
    using var stream = new MemoryStream();
    using var writer = new BinaryWriter(stream);
    writer.Write(40);
    writer.Write(size);
    writer.Write(size * 2);
    writer.Write((short)1);
    writer.Write((short)32);
    writer.Write(0);
    writer.Write(size * size * 4 + maskStride * size);
    writer.Write(0);
    writer.Write(0);
    writer.Write(0);
    writer.Write(0);
    for (var y = size - 1; y >= 0; y--)
        writer.Write(pixels, y * size * 4, size * 4);
    for (var y = size - 1; y >= 0; y--)
    {
        var row = new byte[maskStride];
        for (var x = 0; x < size; x++)
        {
            if (pixels[(y * size + x) * 4 + 3] == 0)
                row[x / 8] |= (byte)(0x80 >> (x % 8));
        }

        writer.Write(row);
    }

    return stream.ToArray();
}

static void WriteIco(string path, int[] sizes)
{
    var images = sizes.Select(size => size >= 256 ? Png(Render(size)) : Dib(Render(size))).ToList();
    using var stream = File.Create(path);
    using var writer = new BinaryWriter(stream);
    writer.Write((short)0);
    writer.Write((short)1);
    writer.Write((short)sizes.Length);
    var offset = 6 + 16 * sizes.Length;
    for (var i = 0; i < sizes.Length; i++)
    {
        writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
        writer.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
        writer.Write((byte)0);
        writer.Write((byte)0);
        writer.Write((short)1);
        writer.Write((short)32);
        writer.Write(images[i].Length);
        writer.Write(offset);
        offset += images[i].Length;
    }

    foreach (var image in images)
        writer.Write(image);
}

// Every size enlarged without smoothing, on a dark and a light taskbar, plus the tray dot.
static BitmapSource PreviewSheet()
{
    int[] sizes = [16, 20, 24, 32, 48];
    const int zoom = 6;
    var width = 40 + sizes.Sum(size => size * zoom + 24) + 2 * (16 * zoom + 24) + 128 + 24;
    var height = 2 * (48 * zoom + 40) + 20;
    var visual = new DrawingVisual();
    RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.NearestNeighbor);
    using (var dc = visual.RenderOpen())
    {
        string[] backgrounds = ["#202020", "#F3F3F3"];
        for (var row = 0; row < 2; row++)
        {
            var y0 = 10 + row * (48 * zoom + 40);
            dc.DrawRectangle(Solid(backgrounds[row]), null, new Rect(0, y0, width, 48 * zoom + 30));
            var x = 20.0;
            foreach (var size in sizes)
            {
                dc.DrawImage(Render(size), new Rect(x, y0 + 15, size * zoom, size * zoom));
                x += size * zoom + 24;
            }

            foreach (var size in new[] { 16, 32 })
            {
                var shown = size == 16 ? 16 * zoom : 16 * zoom;
                dc.DrawImage(WithTrayDot(Render(size)), new Rect(x, y0 + 15, shown, shown));
                x += shown + 24;
            }

            dc.DrawImage(Render(128), new Rect(x, y0 + 15, 128, 128));
        }
    }

    var sheet = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
    sheet.Render(visual);
    return sheet;
}

// The status dot TrayIcons.WithStatus draws in the bottom-right corner.
static BitmapSource WithTrayDot(BitmapSource icon)
{
    var size = icon.PixelWidth;
    var dot = Math.Max(5, size / 3);
    var corner = size - dot - 1;
    var visual = new DrawingVisual();
    using (var dc = visual.RenderOpen())
    {
        dc.DrawImage(icon, new Rect(0, 0, size, size));
        var ring = new Pen(new SolidColorBrush(Color.FromArgb(230, 16, 16, 20)), Math.Max(1, size / 16.0));
        dc.DrawEllipse(Solid("#50D28C"), ring, new Point(corner + dot / 2.0, corner + dot / 2.0), dot / 2.0, dot / 2.0);
    }

    var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
    bitmap.Render(visual);
    return bitmap;
}
