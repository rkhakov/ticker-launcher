using System.Drawing;
using System.Windows.Forms;

namespace TickerLauncher.App.Tray;

internal sealed class TrayController : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly List<IntPtr> _handles = [];
    private readonly Icon _source;
    private readonly Icon _connected;
    private readonly Icon _connecting;
    private readonly Icon _disconnected;

    private readonly ToolStripMenuItem _restartItem;

    public event Action? BalloonClicked;

    public TrayController(Action openPopup, Action openSettings, Action reconnect, Action checkUpdates, Action exit)
    {
        _source = TrayIcons.LoadAppIcon();
        _connected = TrayIcons.WithStatus(_source, Color.FromArgb(80, 210, 140), _handles);
        _connecting = TrayIcons.WithStatus(_source, Color.FromArgb(226, 177, 90), _handles);
        _disconnected = TrayIcons.WithStatus(_source, Color.FromArgb(225, 90, 74), _handles);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Ввести тикер", null, (_, _) => openPopup());
        menu.Items.Add("Настройки", null, (_, _) => openSettings());
        menu.Items.Add("Переподключить", null, (_, _) => reconnect());
        menu.Items.Add("Проверить обновления", null, (_, _) => checkUpdates());
        _restartItem = new ToolStripMenuItem("Перезапустить и обновить") { Visible = false };
        menu.Items.Add(_restartItem);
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
        _icon.BalloonTipClicked += (_, _) => BalloonClicked?.Invoke();
    }

    public void OfferRestart(string version, Action restart)
    {
        _restartItem.Text = "Перезапустить и обновить (" + version + ")";
        _restartItem.Tag = restart;
        _restartItem.Visible = true;
        _restartItem.Click -= OnRestartClick;
        _restartItem.Click += OnRestartClick;
    }

    public void ClearRestart()
    {
        _restartItem.Visible = false;
        _restartItem.Tag = null;
        _restartItem.Click -= OnRestartClick;
    }

    private void OnRestartClick(object? sender, EventArgs e)
    {
        if (_restartItem.Tag is Action restart)
            restart();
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

    public void Balloon(string message, bool info = false)
    {
        try
        {
            _icon.ShowBalloonTip(4000, "Ticker Launcher", message, info ? ToolTipIcon.Info : ToolTipIcon.Warning);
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
        _source.Dispose();
    }
}
