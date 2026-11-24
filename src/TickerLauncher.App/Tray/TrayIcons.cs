using System.Drawing;
using System.IO;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace TickerLauncher.App.Tray;

public static class TrayIcons
{
    public static string? FindAppIconPath()
    {
        var beside = Path.Combine(AppContext.BaseDirectory, "assets", "app.ico");
        if (File.Exists(beside))
            return beside;

        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        for (var i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "assets", "app.ico");
            if (File.Exists(candidate))
                return candidate;
        }

        return null;
    }

    public static Icon LoadAppIcon()
    {
        var path = FindAppIconPath();
        if (path != null)
            return new Icon(path);

        var exe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(exe))
        {
            var extracted = Icon.ExtractAssociatedIcon(exe);
            if (extracted != null)
                return extracted;
        }

        throw new FileNotFoundException("app.ico");
    }

    public static string EmbeddedIconLog()
    {
        try
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe))
                return "exe icon embedded=False";
            using var icon = Icon.ExtractAssociatedIcon(exe);
            if (icon == null || icon.Width <= 0)
                return "exe icon embedded=False";
            return "exe icon embedded=True size=" + icon.Width;
        }
        catch (Exception ex)
        {
            return "exe icon embedded=False " + ex.GetType().Name;
        }
    }

    public static Icon WithStatus(Icon source, Color dot, ICollection<IntPtr> ownedHandles)
    {
        var size = ChooseSize();
        using var bitmap = new Bitmap(size, size);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = SmoothingMode.AntiAlias;
            graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
            graphics.Clear(Color.Transparent);
            using var sized = new Icon(source, size, size);
            graphics.DrawIcon(sized, new Rectangle(0, 0, size, size));

            var dotSize = Math.Max(5, size / 3);
            var x = size - dotSize - 1;
            var y = size - dotSize - 1;
            using var brush = new SolidBrush(dot);
            using var ring = new Pen(Color.FromArgb(230, 16, 16, 20), Math.Max(1, size / 16f));
            graphics.FillEllipse(brush, x, y, dotSize, dotSize);
            graphics.DrawEllipse(ring, x, y, dotSize, dotSize);
        }

        var handle = bitmap.GetHicon();
        ownedHandles.Add(handle);
        return Icon.FromHandle(handle);
    }

    public static int ChooseSize()
    {
        try
        {
            using var graphics = Graphics.FromHwnd(IntPtr.Zero);
            return graphics.DpiX >= 144 ? 32 : 16;
        }
        catch (Exception)
        {
            return 16;
        }
    }

    public static void Destroy(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
            DestroyIcon(handle);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
