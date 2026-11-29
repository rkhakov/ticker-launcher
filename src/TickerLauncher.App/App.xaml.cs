using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using TickerLauncher.App.Native;
using TickerLauncher.App.Theme;
using TickerLauncher.App.Tray;
using TickerLauncher.App.Updates;
using TickerLauncher.App.Windows;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Updates;
using TickerLauncher.Ib;
using Velopack;

namespace TickerLauncher.App;

public partial class App : System.Windows.Application
{
    public const string TrayCreatedLog = "tray created";

    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build().Run();
        if (args.Any(arg => string.Equals(arg, "--update-smoke", StringComparison.OrdinalIgnoreCase)))
            Environment.Exit(AppUpdate.RunSmoke());

        var app = new App();
        app.InitializeComponent();
        app.Run();
    }

    private const string MutexName = @"Local\TickerLauncher.SingleInstance";
    private const string ActivateEventName = @"Local\TickerLauncher.Activate";

    private Mutex? _mutex;
    private EventWaitHandle? _activate;
    private volatile bool _stopping;
    private volatile bool _activatePending;
    private RollingFileLog? _log;
    private AppHost? _host;
    private GlobalHotkey? _hotkey;
    private HwndSource? _hotkeySource;
    private TrayController? _tray;
    private AppUpdate? _updates;
    private string? _pendingUpdate;
    private bool _updateNoticeDeferred;
    private bool _restartWhenPopupCloses;
    private LauncherWindow? _launcher;
    private SettingsWindow? _settings;
    private bool _smoke;

    public App()
    {
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            ReportFatal(args.ExceptionObject as Exception ?? new Exception(args.ExceptionObject?.ToString() ?? "unknown"), "AppDomain");
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            ReportFatal(args.Exception, "Task");
            args.SetObserved();
        };
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        _smoke = e.Args.Any(arg => string.Equals(arg, "--smoke-test", StringComparison.OrdinalIgnoreCase));
        DispatcherUnhandledException += (_, args) =>
        {
            ReportFatal(args.Exception, "Dispatcher");
            args.Handled = true;
        };

        try
        {
            Start(e);
        }
        catch (Exception ex)
        {
            ReportFatal(ex, "Startup");
            if (_smoke)
                Shutdown(1);
        }
    }

    private void Start(StartupEventArgs e)
    {
        Directory.CreateDirectory(LogLocation.DirectoryPath());
        _log = new RollingFileLog(LogLocation.FilePath());
        _log.Info("startup begin pid=" + Environment.ProcessId + (_smoke ? " smoke" : ""));
        _log.Info("version " + AppVersion.Display);

        _activate = new EventWaitHandle(false, EventResetMode.AutoReset, ActivateEventName);
        if (!AcquireInstance())
        {
            _log.Info("second instance, signaling the first");
            try
            {
                _activate.Set();
            }
            catch (Exception ex)
            {
                _log.Error("signal failed: " + ex.Message);
            }

            Shutdown(0);
            return;
        }

        _log.Info("single instance");
        var listener = new Thread(ListenForActivate)
        {
            IsBackground = true,
            Name = "TickerLauncher.Activate"
        };
        listener.Start();

        // Tray before hotkey, settings, and TWS. A failure later must not hide the icon.
        System.Windows.Forms.Application.EnableVisualStyles();
        _tray = new TrayController(OpenPopup, OpenSettings, Reconnect, CheckUpdates, () => Shutdown(0));
        _tray.BalloonClicked += OnBalloonClicked;
        _tray.SetState(TickerLauncher.Ib.LinkState.Disconnected);
        _log.Info(TrayCreatedLog);
        _log.Info(TrayIcons.EmbeddedIconLog());

        var settingsPath = JsonSettingsStore.DefaultPath();
        var firstRun = !File.Exists(settingsPath);
        var store = new JsonSettingsStore(settingsPath);
        var settings = store.Load();
        if (TokenVault.AbsorbLegacy(settings, failed: ex => _log.Error("token protect: " + ex.Message)))
            store.Save(settings);
        _log.Info($"settings loaded group={settings.DisplayGroup} port={settings.Port} clientId={settings.ClientId} firstRun={firstRun}");

        var history = new TickerHistory(settings.HistorySize, Path.Combine(JsonSettingsStore.DefaultDirectory(), "history.json"));
        var connection = new TwConnection(new TwConnectionOptions
        {
            Host = settings.Host,
            Port = settings.Port,
            ClientId = settings.ClientId,
            DefaultGroup = settings.DisplayGroup
        });

        _hotkey = new GlobalHotkey();
        TryAttachHotkeyWindow();
        _host = new AppHost(settings, store, history, _log, connection, _hotkey)
        {
            // A smoke run is a build checking itself: it never points the Run key at its own exe.
            ApplyAutostart = _smoke ? _ => { } : Autostart.Apply
        };
        _host.Toast += message => Dispatcher.BeginInvoke(() => _tray?.Balloon(message));
        _host.UpdateCheckRequested += CheckUpdates;
        _host.RestartForUpdateRequested += RestartForUpdate;
        _host.SettingsChanged += ConfigureUpdates;
        connection.ApiTrace += line => _log.Info(line);
        connection.ApiError += line => _log.Error(line);
        if (_activatePending)
            Dispatcher.BeginInvoke(OpenSettings);
        try
        {
            ThemeManager.Apply(settings.Theme);
        }
        catch (Exception ex)
        {
            _log.Error("theme: " + ex);
        }

        if (!_smoke)
        {
            try
            {
                Autostart.Apply(settings.Autostart);
            }
            catch (Exception ex)
            {
                _log.Error("autostart: " + ex);
            }
        }

        try
        {
            _launcher = new LauncherWindow(_host);
            _launcher.IsVisibleChanged += (_, _) =>
            {
                if (_launcher.IsVisible)
                    return;
                if (_restartWhenPopupCloses)
                {
                    _restartWhenPopupCloses = false;
                    RestartForUpdate();
                    return;
                }

                if (_updateNoticeDeferred && _pendingUpdate != null)
                {
                    _updateNoticeDeferred = false;
                    _tray?.Balloon(UpdateFeed.RestartPrompt(_pendingUpdate), info: true);
                }
            };
            _log.Info("launcher window created");
        }
        catch (Exception ex)
        {
            _log.Error("launcher window: " + ex);
            _tray.Balloon("Окно ввода тикера не создано. Подробности в журнале.");
            if (!_smoke)
                System.Windows.MessageBox.Show(
                    "Окно ввода тикера не создано." + Environment.NewLine + ex.Message + Environment.NewLine + LogLocation.FilePath(),
                    "Ticker Launcher",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            if (_smoke)
            {
                Shutdown(1);
                return;
            }
        }

        if (_smoke)
        {
            RunSmokeUi();
            return;
        }

        _hotkey.Pressed += () =>
        {
            _log.Info("hotkey pressed");
            var previous = NativeWin.GetForegroundWindow();
            Dispatcher.BeginInvoke(() => OpenPopup(previous));
        };

        var hotkeyError = "";
        try
        {
            if (!HotkeyParser.TryParse(settings.Hotkey, out var chord, out _))
            {
                hotkeyError = "Горячая клавиша в настройках не распознана";
                _log.Error("hotkey registration failed " + settings.Hotkey + ": " + hotkeyError);
            }
            else if (!_hotkey.TryApply(chord, out hotkeyError))
                _log.Error("hotkey registration failed " + settings.Hotkey + ": " + hotkeyError);
            else
                _log.Info("hotkey registration success " + HotkeyParser.Format(chord));
        }
        catch (Exception ex)
        {
            hotkeyError = "Не удалось зарегистрировать горячую клавишу";
            _log.Error("hotkey registration failed " + settings.Hotkey + ": " + ex.Message);
        }

        connection.StateChanged += state =>
        {
            Dispatcher.BeginInvoke(() => _tray?.SetState(state));
            var detail = state == TickerLauncher.Ib.LinkState.Disconnected
                ? " " + connection.LastConnectError + " " + connection.LastConnectDetail
                : "";
            _log.Info("link " + state + detail);
        };
        connection.Start();
        _log.Info("connection loop started");
        if (!_smoke)
        {
            _updates = new AppUpdate(_log);
            _updates.Configure(settings, TokenVault.Unprotect(settings.UpdateTokenProtected));
            _host.ShowUpdatesNotChecked(_updates.NeedsToken);
            _updates.Ready += version => Dispatcher.BeginInvoke(() => OnUpdateReady(version));
            _updates.PendingCleared += () => Dispatcher.BeginInvoke(OnUpdateCleared);
            _updates.Note += note => Dispatcher.BeginInvoke(() => OnUpdateNote(note));
            _updates.Start();
        }

        var showSettings = firstRun || !string.IsNullOrEmpty(hotkeyError);
        var balloon = hotkeyError;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (!string.IsNullOrEmpty(balloon))
                _tray?.Balloon(balloon + " Откройте настройки и задайте другое сочетание.");
            if (showSettings)
                OpenSettings();
        }), DispatcherPriority.ApplicationIdle);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _stopping = true;
        try
        {
            _activate?.Set();
        }
        catch (Exception)
        {
        }

        _updates?.Dispose();
        _tray?.Dispose();
        _hotkey?.Dispose();
        try
        {
            _host?.Connection.StopAsync().Wait(TimeSpan.FromSeconds(2));
        }
        catch (Exception)
        {
        }

        _log?.Info("exit");
        _log?.Dispose();
        _mutex?.Dispose();
        base.OnExit(e);
    }

    private void TryAttachHotkeyWindow()
    {
        try
        {
            _hotkeySource = new HwndSource(new HwndSourceParameters("TickerLauncherHotkey")
            {
                Width = 1,
                Height = 1,
                WindowStyle = unchecked((int)0x80000000) // WS_POPUP, not a taskbar window
            });
            _hotkey!.Attach(_hotkeySource);
            _log?.Info("hotkey window ready");
        }
        catch (Exception ex)
        {
            _log?.Error("hotkey window: " + ex);
        }
    }

    private void ListenForActivate()
    {
        var handle = _activate;
        if (handle == null)
            return;

        try
        {
            while (handle.WaitOne())
            {
                if (_stopping)
                    return;
                _activatePending = true;
                _log?.Info("activate requested");
                Dispatcher.BeginInvoke(OpenSettings);
            }
        }
        catch (Exception ex)
        {
            _log?.Error("activate listener: " + ex.Message);
        }
    }

    private bool AcquireInstance()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out var created);
            if (created)
                return true;
            _mutex.Dispose();
            _mutex = null;
            return false;
        }
        catch (AbandonedMutexException)
        {
            _log?.Info("mutex abandoned, taking ownership");
            return true;
        }
    }

    private void RunSmokeUi()
    {
        try
        {
            if (_launcher == null || _host == null)
                throw new InvalidOperationException("launcher window was not created");

            _launcher.Open(IntPtr.Zero);
            var settingsWindow = new SettingsWindow(_host);
            settingsWindow.Show();
            var onScreen = IsOnScreen(_launcher);
            _log!.Info($"popup shown visible={_launcher.IsVisible} onScreen={onScreen} settings={settingsWindow.IsVisible} left={_launcher.Left:0} top={_launcher.Top:0}");
            if (!_launcher.IsVisible || !settingsWindow.IsVisible || !onScreen)
                throw new InvalidOperationException("popup or settings window is not visible on screen");
            settingsWindow.Close();
            _launcher.Hide();
            Shutdown(0);
        }
        catch (Exception ex)
        {
            _log?.Error("smoke ui: " + ex);
            Shutdown(1);
        }
    }

    private static bool IsOnScreen(Window window)
    {
        var dpi = System.Windows.Media.VisualTreeHelper.GetDpi(window);
        var scaleX = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        var scaleY = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;
        var rect = new System.Drawing.Rectangle(
            (int)(window.Left * scaleX),
            (int)(window.Top * scaleY),
            Math.Max(1, (int)(window.ActualWidth * scaleX)),
            Math.Max(1, (int)(window.ActualHeight * scaleY)));
        return System.Windows.Forms.Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(rect));
    }

    private void OpenPopup()
    {
        var previous = NativeWin.GetForegroundWindow();
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(() => OpenPopup(previous));
            return;
        }

        OpenPopup(previous);
    }

    private void OpenPopup(IntPtr previous)
    {
        _log?.Info("popup show requested previous=" + previous);
        if (_launcher == null)
        {
            _log?.Error("popup show skipped: launcher window was not created");
            _tray?.Balloon("Окно ввода тикера не создано. См. журнал.");
            return;
        }

        try
        {
            _launcher.Open(previous);
        }
        catch (Exception ex)
        {
            _log?.Error("popup show: " + ex);
            _tray?.Balloon("Не удалось открыть окно ввода. См. журнал.");
        }
    }

    private bool PopupOpen => _launcher?.IsVisible == true;

    private void OnUpdateReady(string version)
    {
        _pendingUpdate = version;
        _host?.ShowUpdateDownloaded(version);
        _tray?.OfferRestart(version, RestartForUpdate);
        if (UpdateFeed.ShouldNotify(PopupOpen))
            _tray?.Balloon(UpdateFeed.RestartPrompt(version), info: true);
        else
            _updateNoticeDeferred = true;
    }

    /// <summary>The downloaded package is gone: a later download removed it, or it could not be applied.</summary>
    private void OnUpdateCleared()
    {
        _pendingUpdate = null;
        _updateNoticeDeferred = false;
        _restartWhenPopupCloses = false;
        _tray?.ClearRestart();
        _host?.ClearUpdateDownloaded();
    }

    private void OnUpdateNote(UpdateNote note)
    {
        // The feed or token changed after the check: its result is about the previous ones.
        if (_updates == null || note.Source != _updates.Source)
            return;
        // A restart still installs the downloaded package, whatever the feed has now.
        if (note.UserInitiated)
            _tray?.Balloon(_pendingUpdate != null ? UpdateFeed.RestartPrompt(_pendingUpdate) : note.Text, info: true);
        _host?.ShowUpdateNote(note.Text, note.UpToDate);
    }

    private void ConfigureUpdates(AppSettings saved)
    {
        if (_updates == null)
            return;
        // What the last check reported was about the previous feed or token. A downloaded
        // update stays on offer: it installs on the next start whatever they are now.
        if (!_updates.Configure(saved, TokenVault.Unprotect(saved.UpdateTokenProtected)))
            return;
        _host?.ShowUpdatesNotChecked(_updates.NeedsToken);
        // Check the new feed or token now, not in up to four hours.
        if (!_updates.NeedsToken)
            _ = _updates.CheckInBackgroundAsync();
    }

    private void OnBalloonClicked()
    {
        if (_pendingUpdate != null)
            RestartForUpdate();
    }

    private void RestartForUpdate()
    {
        if (PopupOpen)
        {
            _restartWhenPopupCloses = true;
            return;
        }

        if (_updates != null && !_updates.ApplyAndRestart())
        {
            OnUpdateCleared();
            _host?.ShowUpdateNote("Скачанное обновление больше не доступно.");
            _tray?.Balloon("Скачанное обновление больше не доступно. Проверьте обновления ещё раз.", info: true);
        }
    }

    private void CheckUpdates()
    {
        if (_updates == null || _host == null)
            return;
        _ = _host.ShowUpdateCheckAsync(_updates.CheckNowAsync());
    }

    private void Reconnect()
    {
        _log?.Info("reconnect requested");
        _host?.Connection.ReconnectNow();
    }

    private void OpenSettings()
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(OpenSettings);
            return;
        }

        if (_host == null)
            return;
        _activatePending = false;

        try
        {
            if (_settings == null)
            {
                _settings = new SettingsWindow(_host);
                _settings.Closed += (_, _) => _settings = null;
                _settings.Show();
                _settings.Activate();
                _log?.Info("settings shown");
                return;
            }

            _settings.Reactivate();
            _log?.Info("settings activated");
        }
        catch (Exception ex)
        {
            _log?.Error("settings: " + ex);
            _tray?.Balloon("Не удалось открыть настройки. См. журнал.");
        }
    }

    private void ReportFatal(Exception exception, string source)
    {
        try
        {
            _log?.Error(source + " " + exception);
            if (_log == null)
            {
                Directory.CreateDirectory(LogLocation.DirectoryPath());
                File.AppendAllText(LogLocation.FilePath(),
                    $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} ERROR {source} {exception}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
        }

        if (_smoke)
            return;

        try
        {
            var text = source + ": " + exception.Message + Environment.NewLine + LogLocation.FilePath();
            if (Dispatcher.CheckAccess())
                System.Windows.MessageBox.Show(text, "Ticker Launcher", MessageBoxButton.OK, MessageBoxImage.Error);
            else
                Dispatcher.BeginInvoke(() => System.Windows.MessageBox.Show(text, "Ticker Launcher", MessageBoxButton.OK, MessageBoxImage.Error));
        }
        catch (Exception)
        {
        }
    }
}
