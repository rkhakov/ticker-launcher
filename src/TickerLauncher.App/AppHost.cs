using System.IO;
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
    internal const string NotChecked = "Обновления ещё не проверялись";

    private readonly GlobalHotkey _hotkey;
    private string _updateNote;
    private bool _noteIsUpToDate;
    private int _updateChecks;

    public AppHost(AppSettings settings, JsonSettingsStore store, TickerHistory history, RollingFileLog log, TwConnection connection, GlobalHotkey hotkey)
    {
        Settings = settings;
        Store = store;
        History = history;
        Log = log;
        Connection = connection;
        _hotkey = hotkey;
        // App replaces this once the update checker is set up; until then judge by the saved token.
        _updateNote = string.IsNullOrEmpty(settings.UpdateTokenProtected) ? GitHubFeed.Describe(FeedAccess.NoToken) : NotChecked;
        UpdateState = _updateNote;
    }

    public AppSettings Settings { get; private set; }

    public JsonSettingsStore Store { get; }

    public TickerHistory History { get; }

    public RollingFileLog Log { get; }

    public TwConnection Connection { get; }

    public event Action<string>? Toast;

    public event Action? UpdateCheckRequested;

    public event Action<AppSettings>? SettingsChanged;

    /// <summary>
    /// The update line of the «Обновления» section: «Проверяю обновления…» during a check
    /// the user asked for, «Скачана версия X — перезапустить», what the last check reported,
    /// «Обновления ещё не проверялись» or the no-token hint. App keeps it current, on the UI thread.
    /// </summary>
    public string UpdateState { get; private set; }

    /// <summary>The version downloaded and waiting for a restart, or null.</summary>
    public string? DownloadedUpdate { get; private set; }

    /// <summary>True while a check the user asked for runs, including the download of what it found.</summary>
    public bool IsCheckingForUpdates => _updateChecks > 0;

    /// <summary>True while <see cref="UpdateState"/> says that this version is the latest.</summary>
    public bool IsUpToDate => !IsCheckingForUpdates && DownloadedUpdate == null && _noteIsUpToDate;

    /// <summary>Raised on the UI thread after <see cref="UpdateState"/> changes.</summary>
    public event Action? UpdateStateChanged;

    public event Action? RestartForUpdateRequested;

    /// <summary>Writes the Windows autostart entry. Tests replace it so they never touch the real Run key.</summary>
    internal Action<bool> ApplyAutostart { get; init; } = Autostart.Apply;

    /// <summary>Encrypts the update token. Tests replace it to make it fail.</summary>
    internal Func<string, string> ProtectToken { get; init; } = TokenVault.Protect;

    /// <summary>Sends a launch instead of TWS. Tests set it to finish a launch when they choose.</summary>
    internal Func<string, CancellationToken, Task<LaunchResult>>? LaunchOverride { get; init; }

    public void RequestUpdateCheck() => UpdateCheckRequested?.Invoke();

    public void RequestRestartForUpdate() => RestartForUpdateRequested?.Invoke();

    // During a check the user asked for the line says so. Otherwise it shows a downloaded update while
    // there is one: it installs on the next start whatever comes after it. With neither, it shows
    // what the last check reported, or that none ran yet.

    internal void ShowUpdateDownloaded(string version)
    {
        DownloadedUpdate = version;
        RefreshUpdateState();
    }

    /// <summary>The downloaded update is gone: the line goes back to what the last check reported.</summary>
    internal void ClearUpdateDownloaded()
    {
        DownloadedUpdate = null;
        RefreshUpdateState();
    }

    /// <summary>
    /// Shows a check the user asked for until it ends, however it ends. The tray can start another
    /// one meanwhile, so the line waits for the last. Call on the UI thread.
    /// </summary>
    internal async Task ShowUpdateCheckAsync(Task check)
    {
        _updateChecks++;
        try
        {
            RefreshUpdateState();
            await check;
        }
        finally
        {
            _updateChecks--;
            RefreshUpdateState();
        }
    }

    /// <summary>What a check reported.</summary>
    internal void ShowUpdateNote(string note, bool upToDate = false)
    {
        _updateNote = note;
        _noteIsUpToDate = upToDate;
        RefreshUpdateState();
    }

    /// <summary>No check has run for the current feed and token yet.</summary>
    internal void ShowUpdatesNotChecked(bool needsToken) =>
        ShowUpdateNote(needsToken ? GitHubFeed.Describe(FeedAccess.NoToken) : NotChecked);

    private void RefreshUpdateState()
    {
        UpdateState = IsCheckingForUpdates ? "Проверяю обновления…"
            : DownloadedUpdate == null ? _updateNote
            : $"Скачана версия {DownloadedUpdate} — перезапустить";
        UpdateStateChanged?.Invoke();
    }

    public void Notify(string message)
    {
        if (!string.IsNullOrWhiteSpace(message))
            Toast?.Invoke(message);
    }

    /// <summary>Cancelling a launch that has not reached TWS yet throws <see cref="OperationCanceledException"/>.</summary>
    public async Task<LaunchResult> LaunchAsync(string text, CancellationToken cancellationToken = default)
    {
        var result = await (LaunchOverride?.Invoke(text, cancellationToken) ?? Connection.LaunchAsync(text, cancellationToken));
        if (result.Ok)
        {
            History.Remember(result.Symbol, result.LongName, result.PrimaryExchange);
            if (History.LastSaveError is { } historyError)
                Log.Error("history save: " + historyError.Message);
            Log.Info($"group {result.Group} {result.ContractInfo} confirmed={result.Confirmed}");
        }
        else
        {
            Log.Info("launch " + result.Error + " " + result.Message);
        }

        return result;
    }

    /// <summary>Applies one change to a copy of the current settings, then saves and applies it like <see cref="Apply"/>.</summary>
    public SettingsApplyResult Update(Action<AppSettings> change, string? tokenChange = null)
    {
        var copy = Settings.Clone();
        change(copy);
        return Apply(copy, tokenChange);
    }

    /// <summary>
    /// Registers the chord first and saves it only if Windows gave it. A chord that is taken
    /// never reaches the file, and the previous one stays registered. If the file cannot be
    /// written, the previous chord is registered again, so the key that works is the saved one.
    /// </summary>
    public SettingsApplyResult ChangeHotkey(HotkeyChord chord)
    {
        if (!_hotkey.TryApply(chord, out var error))
            return new SettingsApplyResult(false, "Горячая клавиша не включилась: " + error);

        var result = Update(s => s.Hotkey = HotkeyParser.Format(chord));
        if (!result.Saved && HotkeyParser.TryParse(Settings.Hotkey, out var previous, out _))
            _hotkey.TryApply(previous, out _);
        return result;
    }

    /// <summary>
    /// Saves and applies settings. If the file cannot be written, nothing changes and
    /// <see cref="SettingsApplyResult.Saved"/> is false. After a successful save each step
    /// whose value changed runs (App applied the startup values itself); a step that fails
    /// (autostart, hotkey) becomes a warning.
    /// </summary>
    public SettingsApplyResult Apply(AppSettings settings, string? tokenChange = null)
    {
        if (tokenChange != null)
        {
            var fresh = UpdateFeed.NormalizeToken(tokenChange);
            try
            {
                settings.UpdateTokenProtected = fresh == null ? "" : ProtectToken(fresh);
            }
            catch (System.Security.Cryptography.CryptographicException ex)
            {
                // DPAPI fails when the Windows profile is not loaded or its keys are damaged.
                Log.Error("token protect: " + ex.Message);
                return new SettingsApplyResult(false, "Не удалось зашифровать токен: " + ex.Message);
            }
        }

        settings.UpdateToken = null;
        var normalized = SettingsValidator.Normalize(settings);
        try
        {
            Store.Save(normalized);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Error("settings save: " + ex.Message);
            return new SettingsApplyResult(false, "Не удалось записать файл настроек: " + ex.Message);
        }

        // The file now holds the new values. Switch the running app over before the steps
        // that can fail, so memory and disk never disagree.
        var previous = Settings;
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

        // A click changes one value. The other steps are not repeated: the theme swaps the WPF-UI
        // dictionaries and backdrops, autostart rewrites the Run key, the hotkey is unregistered
        // and registered again, and the history size rewrites the history file.
        var warnings = new List<string>();
        if (normalized.HistorySize != previous.HistorySize)
            History.SetCapacity(normalized.HistorySize);
        if (!string.Equals(normalized.Theme, previous.Theme, StringComparison.OrdinalIgnoreCase))
            Try(warnings, "тема", () => ThemeManager.Apply(normalized.Theme));
        if (normalized.Autostart != previous.Autostart)
            Try(warnings, "автозапуск", () => ApplyAutostart(normalized.Autostart));
        Try(warnings, "обновления", () => SettingsChanged?.Invoke(normalized));

        if (!string.Equals(normalized.Hotkey, previous.Hotkey, StringComparison.OrdinalIgnoreCase))
        {
            if (!HotkeyParser.TryParse(normalized.Hotkey, out var chord, out _))
                warnings.Add("горячая клавиша не распознана");
            else if (!_hotkey.TryApply(chord, out var hotkeyError))
                warnings.Add("горячая клавиша не включилась: " + hotkeyError);
        }

        return new SettingsApplyResult(true, string.Join("; ", warnings));
    }

    private void Try(List<string> warnings, string step, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            Log.Error("settings " + step + ": " + ex);
            warnings.Add(step + ": " + ex.Message);
        }
    }
}

public sealed record SettingsApplyResult(bool Saved, string Warning);
