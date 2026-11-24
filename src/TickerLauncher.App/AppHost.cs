using TickerLauncher.App.Native;
using TickerLauncher.App.Updates;
using TickerLauncher.Core.Updates;
using TickerLauncher.App.Theme;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Ib;

namespace TickerLauncher.App;

public sealed class AppHost
{
    private readonly GlobalHotkey _hotkey;

    public AppHost(AppSettings settings, JsonSettingsStore store, TickerHistory history, RollingFileLog log, TwConnection connection, GlobalHotkey hotkey)
    {
        Settings = settings;
        Store = store;
        History = history;
        Log = log;
        Connection = connection;
        _hotkey = hotkey;
    }

    public AppSettings Settings { get; private set; }

    public JsonSettingsStore Store { get; }

    public TickerHistory History { get; }

    public RollingFileLog Log { get; }

    public TwConnection Connection { get; }

    public event Action<string>? Toast;

    public event Action? UpdateCheckRequested;

    public event Action<AppSettings>? SettingsChanged;

    public void RequestUpdateCheck() => UpdateCheckRequested?.Invoke();

    public void Notify(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            Toast?.Invoke(message);
    }

    public async Task<LaunchResult> LaunchAsync(string text)
    {
        var result = await Connection.LaunchAsync(text);
        if (result.Ok)
        {
            History.Remember(result.Symbol);
            Log.Info($"group {result.Group} {result.ContractInfo} confirmed={result.Confirmed}");
        }
        else
        {
            Log.Info("launch " + result.Error + " " + result.Message);
        }

        return result;
    }

    public string Apply(AppSettings settings, string? tokenChange = null)
    {
        if (tokenChange != null)
        {
            var fresh = UpdateFeed.NormalizeToken(tokenChange);
            settings.UpdateTokenProtected = fresh == null ? "" : TokenVault.Protect(fresh);
        }

        settings.UpdateToken = null;
        var normalized = SettingsValidator.Normalize(settings);
        Store.Save(normalized);
        History.SetCapacity(normalized.HistorySize);
        ThemeManager.Apply(normalized.Theme);
        Autostart.Apply(normalized.Autostart);
        Settings = normalized;
        Connection.UpdateOptions(new TwConnectionOptions
        {
            Host = normalized.Host,
            Port = normalized.Port,
            ClientId = normalized.ClientId,
            DefaultGroup = normalized.DisplayGroup,
            ConnectTimeout = TimeSpan.FromSeconds(5),
            RequestTimeout = TimeSpan.FromSeconds(8),
            UpdateSettle = TimeSpan.FromMilliseconds(250)
        });

        if (!HotkeyParser.TryParse(normalized.Hotkey, out var chord, out _))
            return "Некорректная горячая клавиша";

        SettingsChanged?.Invoke(normalized);
        return _hotkey.TryApply(chord, out var error) ? "" : error;
    }
}
