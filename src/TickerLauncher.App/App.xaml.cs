using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using TickerLauncher.App.Native;
using TickerLauncher.App.Theme;
using TickerLauncher.App.Tray;
using TickerLauncher.App.Windows;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Ib;

namespace TickerLauncher.App;

public partial class App : System.Windows.Application
{
    private Mutex? _mutex;
    private AppHost? _host;
    private GlobalHotkey? _hotkey;
    private HwndSource? _hotkeySource;
    private TrayController? _tray;
    private LauncherWindow? _launcher;
    private SettingsWindow? _settings;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (!AcquireInstance())
        {
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            _host?.Log.Error(args.Exception.ToString());
            args.Handled = true;
        };

        var directory = JsonSettingsStore.DefaultDirectory();
        Directory.CreateDirectory(directory);
        var store = new JsonSettingsStore(JsonSettingsStore.DefaultPath());
        var settings = store.Load();
        var log = new RollingFileLog(Path.Combine(directory, "logs", "ticker-launcher.log"));
        var history = new TickerHistory(settings.HistorySize, Path.Combine(directory, "history.json"));
        var connection = new TwConnection(new TwConnectionOptions
        {
            Host = settings.Host,
            Port = settings.Port,
            ClientId = settings.ClientId,
            DefaultGroup = settings.DisplayGroup
        });

        _hotkeySource = new HwndSource(new HwndSourceParameters("TickerLauncherHotkey")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0
        });
        _hotkey = new GlobalHotkey();
        _hotkey.Attach(_hotkeySource);
        _host = new AppHost(settings, store, history, log, connection, _hotkey);
        ThemeManager.Apply(settings.Theme);
        Autostart.Apply(settings.Autostart);

        _launcher = new LauncherWindow(_host);
        _hotkey.Pressed += () =>
        {
            var previous = NativeWin.GetForegroundWindow();
            Dispatcher.BeginInvoke(() => _launcher.Open(previous));
        };

        var hotkeyError = "";
        if (HotkeyParser.TryParse(settings.Hotkey, out var chord, out _) && !_hotkey.TryApply(chord, out hotkeyError))
            log.Error("hotkey: " + hotkeyError);

        connection.StateChanged += state =>
        {
            Dispatcher.BeginInvoke(() => _tray?.SetState(state));
            log.Info("link " + state);
        };

        _tray = new TrayController(OpenSettings, () => connection.ReconnectNow(), Shutdown);
        _tray.SetState(connection.State);
        connection.Start();
        log.Info("started");
        if (!string.IsNullOrEmpty(hotkeyError))
            _tray.Balloon(hotkeyError);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _tray?.Dispose();
        _hotkey?.Dispose();
        if (_host != null)
            _host.Connection.StopAsync().GetAwaiter().GetResult();
        _host?.Log.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private bool AcquireInstance()
    {
        const string name = @"Local\TickerLauncher.SingleInstance";
        try
        {
            _mutex = new Mutex(true, name, out var created);
            if (created)
                return true;
            _mutex.Dispose();
            _mutex = null;
            return false;
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private void OpenSettings()
    {
        if (_host == null)
            return;
        if (_settings == null || !_settings.IsLoaded)
        {
            _settings = new SettingsWindow(_host);
            _settings.Closed += (_, _) => _settings = null;
            _settings.Show();
            return;
        }

        _settings.LoadFrom(_host.Settings);
        _settings.Activate();
    }
}
