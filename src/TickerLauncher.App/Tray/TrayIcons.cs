using System.Drawing;
using System.Runtime.InteropServices;

namespace TickerLauncher.App.Tray;

public static class TrayIcons
{
    public static Icon Create(Color color, ICollection<IntPtr> ownedHandles)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using var brush = new SolidBrush(color);
            graphics.FillEllipse(brush, 3, 3, 26, 26);
            using var ring = new Pen(Color.FromArgb(180, 20, 20, 20), 2);
            graphics.DrawEllipse(ring, 3, 3, 26, 26);
        }

        // FromHandle does not copy the icon. DestroyIcon only after NotifyIcon is gone.
        var handle = bitmap.GetHicon();
        ownedHandles.Add(handle);
        return Icon.FromHandle(handle);
    }

    public static void Destroy(IntPtr handle)
    {
        if (handle != IntPtr.Zero)
            DestroyIcon(handle);
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
