using System.IO;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace TickerLauncher.App.Updates;

/// <summary>
/// Background update checks. Downloads stay off the UI thread and never touch
/// the TWS connection. A downloaded package is applied on the next start, or
/// immediately when the user asks to restart.
/// </summary>
public sealed class AppUpdate : IDisposable
{
    public const string DownloadedLog = "update downloaded";

    private readonly RollingFileLog _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private UpdateManager? _manager;
    private UpdateInfo? _pending;
    private string? _token;
    private string _feed = UpdateFeed.DefaultRepoUrl;
    private int _notInstalledLogged;
    private int _noTokenLogged;

    public AppUpdate(RollingFileLog log) => _log = log;

    public string? PendingVersion { get; private set; }

    public event Action<string>? Ready;

    public event Action<string>? Note;

    public void Configure(AppSettings settings, string? token)
    {
        _feed = UpdateFeed.Resolve(settings.UpdateUrl, Environment.GetEnvironmentVariable("TICKERLAUNCHER_UPDATE_URL"));
        _token = UpdateFeed.NormalizeToken(Environment.GetEnvironmentVariable("TICKERLAUNCHER_UPDATE_TOKEN"))
            ?? UpdateFeed.NormalizeToken(token);
        ReplaceManager();
    }

    public void Start()
    {
        _ = Task.Run(LoopAsync);
    }

    public Task CheckNowAsync() => CheckAsync(userInitiated: true, _stop.Token);

    public void ApplyAndRestart()
    {
        var manager = _manager;
        if (manager == null || _pending == null)
            return;
        _log.Info("update apply " + PendingVersion);
        manager.ApplyUpdatesAndRestart(_pending);
    }

    public void Dispose()
    {
        _stop.Cancel();
        _gate.Dispose();
        _stop.Dispose();
    }

    public static int RunSmoke()
    {
        Directory.CreateDirectory(LogLocation.DirectoryPath());
        using var log = new RollingFileLog(LogLocation.FilePath());
        string? token = null;
        try
        {
            var feed = UpdateFeed.Resolve(null, Environment.GetEnvironmentVariable("TICKERLAUNCHER_UPDATE_URL"));
            token = UpdateFeed.NormalizeToken(Environment.GetEnvironmentVariable("TICKERLAUNCHER_UPDATE_TOKEN"));
            var manager = CreateManager(feed, token);
            if (!manager.IsInstalled)
            {
                log.Info("update smoke skipped: not installed");
                return 2;
            }

            var info = manager.CheckForUpdatesAsync().GetAwaiter().GetResult();
            if (info == null)
            {
                log.Info("update none");
                return 3;
            }

            var version = info.TargetFullRelease.Version.ToString();
            log.Info("update available " + version);
            manager.DownloadUpdatesAsync(info).GetAwaiter().GetResult();
            log.Info(DownloadedLog + " " + version);
            return 0;
        }
        catch (Exception ex)
        {
            log.Error("update smoke: " + UpdateFeed.Redact(ex.ToString(), token));
            return 1;
        }
    }

    private async Task LoopAsync()
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(20), _stop.Token).ConfigureAwait(false);
            while (!_stop.IsCancellationRequested)
            {
                await CheckAsync(userInitiated: false, _stop.Token).ConfigureAwait(false);
                await Task.Delay(UpdateFeed.CheckInterval, _stop.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
        }
    }

    private async Task CheckAsync(bool userInitiated, CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var manager = _manager;
            if (manager == null)
            {
                if (userInitiated)
                    Note?.Invoke(string.IsNullOrEmpty(_token)
                        ? GitHubFeed.Describe(FeedAccess.NoToken)
                        : "Канал обновлений не настроен.");
                return;
            }

            if (!manager.IsInstalled)
            {
                if (Interlocked.Exchange(ref _notInstalledLogged, 1) == 0)
                    _log.Info("updates skipped: not an installed copy");
                if (userInitiated)
                    Note?.Invoke("Обновления включаются после установки через Setup.exe.");
                return;
            }

            _log.Info("update check " + _feed);
            var info = await manager.CheckForUpdatesAsync().ConfigureAwait(false);
            if (info == null)
            {
                _log.Info("update none");
                if (userInitiated)
                    Note?.Invoke("Обновлений нет. Версия " + AppVersion.Display);
                return;
            }

            var version = info.TargetFullRelease.Version.ToString();
            await manager.DownloadUpdatesAsync(info).ConfigureAwait(false);
            _pending = info;
            PendingVersion = version;
            _log.Info(DownloadedLog + " " + version);
            Ready?.Invoke(version);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            var message = UpdateFeed.Redact(ex.Message, _token);
            _log.Error("update check: " + message);
            if (userInitiated)
                Note?.Invoke("Не удалось проверить обновления.");
        }
        finally
        {
            _gate.Release();
        }
    }

    private void ReplaceManager()
    {
        _pending = null;
        PendingVersion = null;
        if (UpdateFeed.IsGitHubRepository(_feed) && string.IsNullOrEmpty(_token))
        {
            _manager = null;
            if (Interlocked.Exchange(ref _noTokenLogged, 1) == 0)
                _log.Info("updates skipped: no token");
            return;
        }

        _noTokenLogged = 0;
        try
        {
            _manager = CreateManager(_feed, _token);
        }
        catch (Exception ex)
        {
            _manager = null;
            _log.Error("update source: " + UpdateFeed.Redact(ex.Message, _token));
        }
    }

    private static UpdateManager CreateManager(string feed, string? token)
    {
        if (UpdateFeed.IsGitHubRepository(feed))
            return new UpdateManager(new GithubSource(feed, token, false));
        return new UpdateManager(feed);
    }
}
