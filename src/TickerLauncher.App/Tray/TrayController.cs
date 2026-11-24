using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using TickerLauncher.Ib;

namespace TickerLauncher.App.Tray;

internal sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _connected;
    private readonly Icon _connecting;
    private readonly Icon _disconnected;

    public TrayController(Action openSettings, Action reconnect, Action exit)
    {
        _connected = CreateIcon(Color.FromArgb(80, 210, 140));
        _connecting = CreateIcon(Color.FromArgb(226, 177, 90));
        _disconnected = CreateIcon(Color.FromArgb(225, 90, 74));

        var menu = new ContextMenuStrip();
        menu.Items.Add("Настройки", null, (_, _) => openSettings());
        menu.Items.Add("Переподключить", null, (_, _) => reconnect());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = _disconnected,
            Visible = true,
            Text = "Ticker Launcher — нет соединения",
            ContextMenuStrip = menu
        };
        _icon.DoubleClick += (_, _) => openSettings();
    }

    public void SetState(TickerLauncher.Ib.LinkState state)
    {
        switch (state)
        {
            case TickerLauncher.Ib.LinkState.Connected:
                _icon.Icon = _connected;
                _icon.Text = "Ticker Launcher — подключено к TWS";
                break;
            case TickerLauncher.Ib.LinkState.Connecting:
                _icon.Icon = _connecting;
                _icon.Text = "Ticker Launcher — подключение…";
                break;
            default:
                _icon.Icon = _disconnected;
                _icon.Text = "Ticker Launcher — нет соединения";
                break;
        }
    }

    public void Balloon(string message) => _icon.ShowBalloonTip(2500, "Ticker Launcher", message, ToolTipIcon.Warning);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _connected.Dispose();
        _connecting.Dispose();
        _disconnected.Dispose();
    }

    private static Icon CreateIcon(Color color)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var graphics = Graphics.FromImage(bitmap))
        {
            graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            graphics.Clear(Color.Transparent);
            using var brush = new SolidBrush(color);
            graphics.FillEllipse(brush, 3, 3, 26, 26);
            using var ring = new Pen(Color.FromArgb(40, 0, 0, 0), 2);
            graphics.DrawEllipse(ring, 3, 3, 26, 26);
        }

        var handle = bitmap.GetHicon();
        try
        {
            using var temporary = Icon.FromHandle(handle);
            return (Icon)temporary.Clone();
        }
        finally
        {
            DestroyIcon(handle);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr handle);
}
