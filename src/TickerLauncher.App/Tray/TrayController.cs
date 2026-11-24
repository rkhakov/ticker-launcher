using System.Drawing;
using System.Windows.Forms;

namespace TickerLauncher.App.Tray;

internal sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly List<IntPtr> _handles = [];
    private readonly Icon _connected;
    private readonly Icon _connecting;
    private readonly Icon _disconnected;

    public TrayController(Action openPopup, Action openSettings, Action reconnect, Action exit)
    {
        _connected = TrayIcons.Create(Color.FromArgb(80, 210, 140), _handles);
        _connecting = TrayIcons.Create(Color.FromArgb(226, 177, 90), _handles);
        _disconnected = TrayIcons.Create(Color.FromArgb(225, 90, 74), _handles);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Ввести тикер", null, (_, _) => openPopup());
        menu.Items.Add("Настройки", null, (_, _) => openSettings());
        menu.Items.Add("Переподключить", null, (_, _) => reconnect());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Выход", null, (_, _) => exit());

        _icon = new NotifyIcon
        {
            Icon = _disconnected,
            Text = "Ticker Launcher",
            Visible = true,
            ContextMenuStrip = menu
        };
        _icon.MouseClick += (_, args) =>
        {
            if (args.Button == MouseButtons.Left)
                openPopup();
        };
    }

    public void SetState(TickerLauncher.Ib.LinkState state)
    {
        switch (state)
        {
            case TickerLauncher.Ib.LinkState.Connected:
                _icon.Icon = _connected;
                _icon.Text = "Ticker Launcher: TWS подключена";
                break;
            case TickerLauncher.Ib.LinkState.Connecting:
                _icon.Icon = _connecting;
                _icon.Text = "Ticker Launcher: подключение";
                break;
            default:
                _icon.Icon = _disconnected;
                _icon.Text = "Ticker Launcher: нет соединения";
                break;
        }
    }

    public void Balloon(string message)
    {
        try
        {
            _icon.ShowBalloonTip(4000, "Ticker Launcher", message, ToolTipIcon.Warning);
        }
        catch (Exception)
        {
            // A missing balloon must not take the tray down.
        }
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        foreach (var handle in _handles)
            TrayIcons.Destroy(handle);
        _handles.Clear();
    }
}
