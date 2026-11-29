using System.IO;
using TickerLauncher.App.Updates;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Updates;
using Xunit;

namespace TickerLauncher.App.Tests;

public class AppUpdateTests : IDisposable
{
    private const string FirstToken = "ghp_first_token_1";
    private const string SecondToken = "ghp_second_token_2";

    private static readonly string UpToDate = "Обновлений нет. Установлена последняя версия " + AppVersion.Display;

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "tl-updates-" + Guid.NewGuid().ToString("N"));
    private readonly RollingFileLog _log;
    private readonly List<FakeClient> _clients = [];

    public AppUpdateTests()
    {
        Directory.CreateDirectory(_dir);
        _log = new RollingFileLog(Path.Combine(_dir, "log.txt"));
    }

    /// <summary>The version the feed offers next; null for none.</summary>
    private string? Offered { get; set; } = "1.2.3";

    /// <summary>The newest package downloaded and verified on disk: what Velopack installs on a restart or the next start.</summary>
    private string? OnDisk { get; set; }

    public void Dispose()
    {
        _log.Dispose();
        Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task A_download_that_ends_after_the_token_changed_is_still_offered()
    {
        // Velopack installs a downloaded package on the next start whatever the token is by then.
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        var first = _clients[0];
        first.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string? ready = null;
        updates.Ready += version => ready = version;

        var check = updates.CheckNowAsync();
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        updates.Configure(new AppSettings(), SecondToken);
        first.Hold.SetResult();
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal("1.2.3", ready);
        Assert.Equal("1.2.3", updates.PendingVersion);
        Assert.True(updates.ApplyAndRestart());
        Assert.Equal(1, first.Applied);
    }

    [Fact]
    public async Task Changing_the_feed_or_removing_the_token_keeps_a_downloaded_update()
    {
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        await updates.CheckNowAsync();
        Assert.Equal("1.2.3", updates.PendingVersion);

        updates.Configure(new AppSettings { UpdateUrl = "https://updates.example.com/feed" }, FirstToken);
        updates.Configure(new AppSettings(), null);

        Assert.True(updates.NeedsToken);
        Assert.Equal("1.2.3", updates.PendingVersion);
        Assert.True(updates.ApplyAndRestart());
        Assert.Equal(1, _clients[0].Applied);
    }

    [Fact]
    public async Task A_failed_download_that_removed_the_offered_package_withdraws_the_offer()
    {
        // Velopack's download cleans up every other package even when the download fails.
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        await updates.CheckNowAsync();
        var cleared = 0;
        updates.PendingCleared += () => cleared++;

        Offered = "1.2.4";
        _clients[0].FailWith = new IOException("connection reset");
        _clients[0].CleansDisk = true;
        await updates.CheckNowAsync();

        Assert.Equal(1, cleared);
        Assert.Null(updates.PendingVersion);
        Assert.False(updates.ApplyAndRestart());
    }

    [Fact]
    public async Task The_same_download_found_again_is_not_announced_again()
    {
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        var ready = new List<string>();
        updates.Ready += ready.Add;

        await updates.CheckNowAsync();
        await updates.CheckInBackgroundAsync();

        Assert.Equal(["1.2.3"], ready);
    }

    [Fact]
    public async Task A_check_the_user_asked_for_answers_when_the_update_is_already_on_offer()
    {
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        await updates.CheckInBackgroundAsync();
        var ready = new List<string>();
        updates.Ready += ready.Add;

        await updates.CheckNowAsync();

        Assert.Equal(["1.2.3"], ready);
    }

    [Fact]
    public async Task A_timed_out_request_is_a_failed_check_and_the_checks_go_on()
    {
        // HttpClient reports its timeout as TaskCanceledException; the background loop ends on cancellation.
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        _clients[0].FailWith = new TaskCanceledException("timeout");
        var notes = new List<string>();
        updates.Note += note => notes.Add(note.Text);

        await updates.CheckInBackgroundAsync();

        Assert.Equal(["Не удалось проверить обновления."], notes);
    }

    [Fact]
    public void Configure_reports_whether_the_feed_or_token_changed()
    {
        using var updates = NewUpdates();

        Assert.True(updates.Configure(new AppSettings(), FirstToken));
        Assert.False(updates.Configure(new AppSettings { Theme = "light" }, FirstToken));
        Assert.True(updates.Configure(new AppSettings(), SecondToken));
    }

    [Fact]
    public async Task A_background_check_reports_what_it_found_without_asking_for_a_balloon()
    {
        Offered = null;
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        var notes = new List<(string Text, bool UserInitiated)>();
        updates.Note += note => notes.Add((note.Text, note.UserInitiated));

        await updates.CheckInBackgroundAsync();
        await updates.CheckNowAsync();

        Assert.Equal(
            [(UpToDate, false), (UpToDate, true)],
            notes);
    }

    [Fact]
    public async Task A_check_on_the_previous_token_reports_nothing_about_the_new_one()
    {
        Offered = null;
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        var first = _clients[0];
        first.Hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var notes = new List<string>();
        updates.Note += note => notes.Add(note.Text);

        var check = updates.CheckNowAsync();
        await first.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        updates.Configure(new AppSettings(), SecondToken);
        first.Hold.SetResult();
        await check.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Empty(notes);
    }

    [Fact]
    public async Task A_note_names_the_feed_and_token_it_was_about()
    {
        // App compares it on the UI thread: a change can land between the check and the note.
        Offered = null;
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        UpdateNote? note = null;
        updates.Note += reported => note = reported;

        await updates.CheckNowAsync();
        Assert.Equal(updates.Source, note?.Source);

        updates.Configure(new AppSettings(), SecondToken);
        Assert.NotEqual(updates.Source, note?.Source);
    }

    [Fact]
    public async Task Only_a_check_that_found_nothing_newer_says_the_version_is_the_latest()
    {
        Offered = null;
        using var updates = NewUpdates();
        var notes = new List<bool>();
        updates.Note += note => notes.Add(note.UpToDate);

        updates.Configure(new AppSettings(), null);
        await updates.CheckNowAsync();
        updates.Configure(new AppSettings(), FirstToken);
        await updates.CheckNowAsync();
        Offered = "1.2.3";
        _clients[0].FailWith = new IOException("connection reset");
        await updates.CheckNowAsync();

        Assert.Equal([false, true, false], notes);
    }

    [Fact]
    public async Task A_found_update_that_is_not_on_disk_after_the_download_is_reported()
    {
        // Without a note the line would go back to an older one, such as «Установлена последняя версия».
        using var updates = NewUpdates();
        updates.Configure(new AppSettings(), FirstToken);
        _clients[0].LosesDownload = true;
        var notes = new List<(string Text, bool UpToDate)>();
        updates.Note += note => notes.Add((note.Text, note.UpToDate));

        await updates.CheckNowAsync();

        Assert.Equal([("Не удалось подготовить обновление.", false)], notes);
        Assert.Null(updates.PendingVersion);
    }

    [Fact]
    public async Task A_subscriber_that_throws_does_not_leave_the_update_line_checking()
    {
        var host = SettingsWindowTests.NewHost(HostDir());
        var calls = 0;
        host.UpdateStateChanged += () =>
        {
            if (++calls == 1)
                throw new InvalidOperationException("window");
        };

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.ShowUpdateCheckAsync(Task.CompletedTask));

        Assert.False(host.IsCheckingForUpdates);
    }

    [Fact]
    public async Task An_update_downloaded_during_a_check_is_on_the_update_line_after_it()
    {
        var host = SettingsWindowTests.NewHost(HostDir());
        var check = new TaskCompletionSource();
        var shown = host.ShowUpdateCheckAsync(check.Task);

        host.ShowUpdateDownloaded("1.2.3");
        Assert.Equal("Проверяю обновления…", host.UpdateState);
        Assert.Equal("1.2.3", host.DownloadedUpdate);

        check.SetResult();
        await shown;
        Assert.Equal("Скачана версия 1.2.3 — перезапустить", host.UpdateState);
    }

    [Fact]
    public async Task The_update_line_shows_a_check_until_the_last_one_ends()
    {
        var host = SettingsWindowTests.NewHost(HostDir());
        var before = host.UpdateState;
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();

        var showFirst = host.ShowUpdateCheckAsync(first.Task);
        var showSecond = host.ShowUpdateCheckAsync(second.Task);
        Assert.True(host.IsCheckingForUpdates);
        Assert.Equal("Проверяю обновления…", host.UpdateState);

        first.SetResult();
        await showFirst;
        Assert.True(host.IsCheckingForUpdates);

        second.SetResult();
        await showSecond;
        Assert.False(host.IsCheckingForUpdates);
        Assert.Equal(before, host.UpdateState);
    }

    [Fact]
    public async Task A_check_that_throws_does_not_leave_the_update_line_checking()
    {
        var host = SettingsWindowTests.NewHost(HostDir());

        await Assert.ThrowsAsync<IOException>(() => host.ShowUpdateCheckAsync(Task.FromException(new IOException("gone"))));

        Assert.False(host.IsCheckingForUpdates);
    }

    [Fact]
    public void A_later_note_or_change_withdraws_the_latest_version_mark()
    {
        var host = SettingsWindowTests.NewHost(HostDir());

        host.ShowUpdateNote(UpToDate, upToDate: true);
        Assert.True(host.IsUpToDate);
        host.ShowUpdateNote("Не удалось проверить обновления.");
        Assert.False(host.IsUpToDate);

        host.ShowUpdateNote(UpToDate, upToDate: true);
        host.ShowUpdatesNotChecked(needsToken: false);
        Assert.False(host.IsUpToDate);
    }

    [Fact]
    public void Before_a_check_the_update_line_does_not_claim_there_are_no_updates()
    {
        var host = SettingsWindowTests.NewHost(HostDir());

        host.ShowUpdatesNotChecked(needsToken: false);
        Assert.Equal("Обновления ещё не проверялись", host.UpdateState);

        host.ShowUpdatesNotChecked(needsToken: true);
        Assert.Equal(GitHubFeed.Describe(FeedAccess.NoToken), host.UpdateState);
    }

    [Fact]
    public void A_downloaded_update_stays_on_the_update_line_whatever_a_later_check_or_change_reports()
    {
        var host = SettingsWindowTests.NewHost(HostDir());
        host.ShowUpdateDownloaded("1.2.3");

        host.ShowUpdatesNotChecked(needsToken: true);
        host.ShowUpdateNote(UpToDate, upToDate: true);

        Assert.False(host.IsUpToDate);
        Assert.Equal("Скачана версия 1.2.3 — перезапустить", host.UpdateState);
        Assert.Equal("1.2.3", host.DownloadedUpdate);
    }

    [Fact]
    public void A_withdrawn_download_shows_what_the_last_check_reported()
    {
        var host = SettingsWindowTests.NewHost(HostDir());
        host.ShowUpdateNote("Не удалось проверить обновления.");
        host.ShowUpdateDownloaded("1.2.3");

        host.ClearUpdateDownloaded();

        Assert.Equal("Не удалось проверить обновления.", host.UpdateState);
        Assert.Null(host.DownloadedUpdate);
    }

    [Fact]
    public void A_token_that_cannot_be_encrypted_is_not_saved()
    {
        // DPAPI fails when the Windows profile is not loaded or its keys are damaged.
        var dir = HostDir();
        var host = SettingsWindowTests.NewHost(dir, protectToken: _ => throw new System.Security.Cryptography.CryptographicException("profile keys"));

        var result = host.Update(_ => { }, "ghp_valid_token_1");

        Assert.False(result.Saved);
        Assert.Contains("profile keys", result.Warning);
        Assert.True(string.IsNullOrEmpty(host.Settings.UpdateTokenProtected));
        Assert.False(File.Exists(Path.Combine(dir, "settings.json")));
    }

    [Fact]
    public void A_legacy_token_that_cannot_be_encrypted_leaves_the_file_without_it()
    {
        var settings = new AppSettings { UpdateToken = "ghp_legacy_token_1" };

        var save = TokenVault.AbsorbLegacy(settings, _ => throw new System.Security.Cryptography.CryptographicException("profile keys"));

        Assert.True(save);
        Assert.Null(settings.UpdateToken);
        Assert.True(string.IsNullOrEmpty(settings.UpdateTokenProtected));
    }

    private string HostDir()
    {
        var dir = Path.Combine(_dir, "host");
        Directory.CreateDirectory(dir);
        return dir;
    }

    // The developer's TICKERLAUNCHER_UPDATE_URL / _TOKEN must not change what these tests see.
    private AppUpdate NewUpdates() => new(_log, (feed, token) =>
    {
        var client = new FakeClient(this);
        _clients.Add(client);
        return client;
    }, _ => null);

    private sealed class FakeClient(AppUpdateTests disk) : IUpdateClient
    {
        public TaskCompletionSource? Hold { get; set; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Exception? FailWith { get; set; }

        /// <summary>Like Velopack: a download removes the other packages, even when it fails.</summary>
        public bool CleansDisk { get; set; }

        /// <summary>The download succeeds, but its package is gone from the disk right after it.</summary>
        public bool LosesDownload { get; set; }

        public int Applied { get; private set; }

        public bool IsInstalled => true;

        public string? PendingRestart => disk.OnDisk;

        public async Task<string?> DownloadNewerAsync()
        {
            Started.TrySetResult();
            if (Hold != null)
                await Hold.Task;
            var offered = disk.Offered;
            if (offered == null)
                return null;
            if (CleansDisk && disk.OnDisk != offered)
                disk.OnDisk = null;
            if (FailWith != null)
                throw FailWith;
            disk.OnDisk = LosesDownload ? null : offered;
            return offered;
        }

        public bool ApplyAndRestart()
        {
            if (disk.OnDisk == null)
                return false;
            Applied++;
            return true;
        }
    }
}
