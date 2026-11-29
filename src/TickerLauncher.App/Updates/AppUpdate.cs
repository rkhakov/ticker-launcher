using System.IO;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Updates;
using Velopack;
using Velopack.Sources;

namespace TickerLauncher.App.Updates;

/// <summary>What a check found when nothing new was downloaded.</summary>
/// <param name="UserInitiated">True when the user asked for the check (App shows a balloon).</param>
/// <param name="Source">The <see cref="AppUpdate.Source"/> the check ran on; a later change makes the note stale.</param>
/// <param name="UpToDate">True when the feed answered and has nothing newer than this version.</param>
public sealed record UpdateNote(string Text, bool UserInitiated, int Source, bool UpToDate = false);

/// <summary>
/// Background update checks. Downloads stay off the UI thread and never touch
/// the TWS connection. A downloaded package is applied on the next start, or
/// immediately when the user asks to restart. What is on offer is what Velopack
/// would install (<see cref="IUpdateClient.PendingRestart"/>), read after every check:
/// Velopack applies it on the next start whatever the feed and token are by then,
/// and its download removes other packages even when it fails.
/// </summary>
public sealed class AppUpdate : IDisposable
{
    public const string DownloadedLog = "update downloaded";

    private readonly RollingFileLog _log;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _stop = new();
    private readonly object _sync = new();
    private readonly Func<string, string?, IUpdateClient> _createClient;
    private readonly Func<string, string?> _environment;
    private bool _configured;
    private int _source;
    private IUpdateClient? _client;
    private IUpdateClient? _pendingClient;
    private string? _token;
    private string _feed = UpdateFeed.DefaultRepoUrl;
    private int _notInstalledLogged;
    private int _noTokenLogged;

    public AppUpdate(RollingFileLog log)
        : this(log, (feed, token) => new VelopackClient(CreateManager(feed, token)), Environment.GetEnvironmentVariable)
    {
    }

    /// <summary>Tests pass a factory that stands in for Velopack, and their own environment.</summary>
    internal AppUpdate(RollingFileLog log, Func<string, string?, IUpdateClient> createClient, Func<string, string?> environment)
    {
        _log = log;
        _createClient = createClient;
        _environment = environment;
    }

    /// <summary>The version a restart installs, or null.</summary>
    public string? PendingVersion { get; private set; }

    /// <summary>True while checks are off because the feed is a GitHub repository and there is no token.</summary>
    public bool NeedsToken { get; private set; }

    /// <summary>Counts feed and token changes. A note from a check on an earlier one is stale.</summary>
    public int Source
    {
        get
        {
            lock (_sync)
                return _source;
        }
    }

    /// <summary>A package is downloaded and a restart installs it (raised again only for another version).</summary>
    public event Action<string>? Ready;

    /// <summary>The package on offer is gone, so a restart would install nothing.</summary>
    public event Action? PendingCleared;

    public event Action<UpdateNote>? Note;

    /// <summary>Returns true when the feed or the token changed (or on the first call).</summary>
    public bool Configure(AppSettings settings, string? token)
    {
        var feed = UpdateFeed.Resolve(settings.UpdateUrl, _environment("TICKERLAUNCHER_UPDATE_URL"));
        var normalizedToken = UpdateFeed.NormalizeToken(_environment("TICKERLAUNCHER_UPDATE_TOKEN"))
            ?? UpdateFeed.NormalizeToken(token);

        lock (_sync)
        {
            // Saving unrelated settings (theme, port) does not rebuild the client.
            if (_configured && string.Equals(feed, _feed, StringComparison.Ordinal)
                && string.Equals(normalizedToken, _token, StringComparison.Ordinal))
                return false;

            _configured = true;
            _feed = feed;
            _token = normalizedToken;
            _source++;
            ReplaceClient();
        }

        return true;
    }

    public void Start()
    {
        _ = Task.Run(LoopAsync);
    }

    // On a pool thread: up to its first real await a check would run on the caller's (UI) thread,
    // and Velopack may copy a package from a local feed without yielding.
    public Task CheckNowAsync() => Task.Run(() => CheckAsync(userInitiated: true, _stop.Token));

    /// <summary>A check as the background loop runs it: its note asks for no balloon.</summary>
    internal Task CheckInBackgroundAsync() => Task.Run(() => CheckAsync(userInitiated: false, _stop.Token));

    /// <summary>Returns false when there is nothing downloaded to apply.</summary>
    public bool ApplyAndRestart()
    {
        IUpdateClient? client;
        string? version;
        lock (_sync)
        {
            client = _pendingClient;
            version = PendingVersion;
        }

        if (client == null)
        {
            _log.Info("update apply skipped: nothing downloaded");
            return false;
        }

        _log.Info("update apply " + version);
        if (client.ApplyAndRestart())
            return true;

        _log.Info("update apply skipped: the package is gone");
        lock (_sync)
        {
            _pendingClient = null;
            PendingVersion = null;
        }

        return false;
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
        IUpdateClient? client;
        string feed;
        string? token;
        int source;
        lock (_sync)
        {
            // One snapshot: a change while the check runs must not mix the old client with the new token.
            client = _client;
            feed = _feed;
            token = _token;
            source = _source;
        }

        try
        {
            if (client == null)
            {
                Report(source, string.IsNullOrEmpty(token)
                    ? GitHubFeed.Describe(FeedAccess.NoToken)
                    : "Канал обновлений не настроен.", userInitiated);
                return;
            }

            if (!client.IsInstalled)
            {
                if (Interlocked.Exchange(ref _notInstalledLogged, 1) == 0)
                    _log.Info("updates skipped: not an installed copy");
                Report(source, "Обновления включаются после установки через Setup.exe.", userInitiated);
                return;
            }

            _log.Info("update check " + feed);
            string? found = null;
            try
            {
                found = await client.DownloadNewerAsync().ConfigureAwait(false);
                if (found == null)
                {
                    _log.Info("update none");
                    Report(source, "Обновлений нет. Установлена последняя версия " + AppVersion.Display, userInitiated, upToDate: true);
                }
                else
                {
                    _log.Info(DownloadedLog + " " + found);
                }
            }
            // HttpClient reports its timeout as TaskCanceledException. Only the app stopping ends the checks.
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                _log.Error("update check: " + UpdateFeed.Redact(ex.Message, token));
                Report(source, "Не удалось проверить обновления.", userInitiated);
            }

            // A check the user asked for answers even when the package it found is already on offer.
            if (!RefreshPending(client) && userInitiated && found != null && found == PendingVersion)
                Ready?.Invoke(found);
            // Found, but there is nothing to install: an earlier «Установлена последняя версия» must not stay.
            if (found != null && PendingVersion == null)
            {
                _log.Error("update " + found + " is not on disk after the download");
                Report(source, "Не удалось подготовить обновление.", userInitiated);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            // Anything else (IsInstalled, a subscriber) must not end the background loop silently.
            _log.Error("update check: " + UpdateFeed.Redact(ex.ToString(), token));
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Offers what a restart would install. The package stays on offer when the feed or token changed,
    /// and goes when a later download removed it, even a failed one.
    /// </summary>
    /// <returns>True when the offer changed and was announced.</returns>
    private bool RefreshPending(IUpdateClient client)
    {
        string? version;
        try
        {
            version = client.PendingRestart;
        }
        catch (Exception ex)
        {
            _log.Error("update pending: " + ex.Message);
            return false;
        }

        lock (_sync)
        {
            if (string.Equals(version, PendingVersion, StringComparison.Ordinal))
                return false;
            PendingVersion = version;
            _pendingClient = version == null ? null : client;
        }

        if (version == null)
            PendingCleared?.Invoke();
        else
            Ready?.Invoke(version);
        return true;
    }

    /// <summary>Raises <see cref="Note"/> unless the feed or token changed while the check ran: its result was about those.</summary>
    private void Report(int source, string message, bool userInitiated, bool upToDate = false)
    {
        lock (_sync)
        {
            if (source != _source)
                return;
        }

        Note?.Invoke(new UpdateNote(message, userInitiated, source, upToDate));
    }

    private void ReplaceClient()
    {
        NeedsToken = UpdateFeed.IsGitHubRepository(_feed) && string.IsNullOrEmpty(_token);
        if (NeedsToken)
        {
            _client = null;
            if (Interlocked.Exchange(ref _noTokenLogged, 1) == 0)
                _log.Info("updates skipped: no token");
            return;
        }

        _noTokenLogged = 0;
        try
        {
            _client = _createClient(_feed, _token);
        }
        catch (Exception ex)
        {
            _client = null;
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
