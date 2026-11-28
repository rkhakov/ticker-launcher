using System.Net;
using System.Net.Http;
using System.Text;
using TickerLauncher.Core.Contracts;
using TickerLauncher.Core.Theme;
using TickerLauncher.Core.Updates;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Reconnect;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Text;
using TickerLauncher.Core.Ticker;
using Xunit;

namespace TickerLauncher.Core.Tests;

public class CoreLogicTests
{
    [Fact]
    public void History_keeps_company_name_and_reads_legacy_file()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tl-hist-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "history.json");
        File.WriteAllText(path, "[\"MSFT\",\"brk.b\"]");
        var history = new TickerHistory(10, path);
        Assert.Equal(["MSFT", "BRK B"], history.Items);
        Assert.Equal(new HistoryEntry("MSFT", "", ""), history.Find("msft"));

        history.Remember("AAPL", "Apple Inc.", "NASDAQ");
        history.Remember("aapl");
        Assert.Equal(new HistoryEntry("AAPL", "Apple Inc.", "NASDAQ"), new TickerHistory(10, path).Find("AAPL"));
    }

    [Fact]
    public void Corrupt_history_starts_empty()
    {
        var path = Path.Combine(Path.GetTempPath(), "tl-bad-" + Guid.NewGuid().ToString("N") + ".json");
        File.WriteAllText(path, "{ not json");
        Assert.Empty(new TickerHistory(10, path).Items);
    }

    [Theory]
    [InlineData("aapl", "AAPL", 1, false)]
    [InlineData("  Msft ", "MSFT", 1, false)]
    [InlineData("2 AAPL", "AAPL", 2, true)]
    [InlineData("2:msft", "MSFT", 2, true)]
    [InlineData("7\tIBM", "IBM", 7, true)]
    [InlineData("brk.b", "BRK B", 1, false)]
    [InlineData("3 BRK.B", "BRK B", 3, true)]
    public void Parses_tickers_and_group_prefix(string raw, string symbol, int group, bool specified)
    {
        Assert.True(TickerParser.TryParse(raw, 1, out var parsed, out var error));
        Assert.Equal(TickerError.None, error);
        Assert.Equal(symbol, parsed.Symbol);
        Assert.Equal(group, parsed.DisplayGroup);
        Assert.Equal(specified, parsed.GroupSpecified);
    }

    [Theory]
    [InlineData("", TickerError.Empty)]
    [InlineData("   ", TickerError.Empty)]
    [InlineData("8 AAPL", TickerError.InvalidGroup)]
    [InlineData("0 MSFT", TickerError.InvalidGroup)]
    [InlineData("AAPL!", TickerError.Invalid)]
    [InlineData("TOOLONG", TickerError.Invalid)]
    public void Rejects_bad_input(string raw, TickerError expected)
    {
        Assert.False(TickerParser.TryParse(raw, 1, out _, out var error));
        Assert.Equal(expected, error);
    }

    [Fact]
    public void Filters_out_options_warrants_and_non_usd()
    {
        var rows = new List<ContractCandidate>
        {
            new(1, "MSFT", "OPT", "USD", "SMART", "", "", "call"),
            new(2, "MSFT", "WAR", "USD", "SMART", "", "", "warrant"),
            new(3, "MSFT", "FUT", "USD", "SMART", "", "", "future"),
            new(4, "MSFT", "STK", "EUR", "SMART", "NYSE", "MSFT", "euro listing")
        };

        var result = StockContractSelector.Select("MSFT", rows);

        Assert.False(result.Ok);
        Assert.Equal(SelectionError.NotAStock, result.Error);
    }

    [Fact]
    public void Empty_results_are_not_found()
    {
        var result = StockContractSelector.Select("AAPL", []);
        Assert.Equal(SelectionError.NotFound, result.Error);
    }

    [Fact]
    public void Picks_preferred_us_primary_then_lowest_conid()
    {
        var rows = new List<ContractCandidate>
        {
            new(500, "IBM", "STK", "USD", "SMART", "ARCA", "IBM", "arca"),
            new(90, "IBM", "STK", "USD", "SMART", "NYSE", "IBM", "nyse high"),
            new(10, "IBM", "STK", "USD", "SMART", "NYSE", "IBM", "nyse low"),
            new(1, "IBM", "OPT", "USD", "SMART", "", "IBM", "option"),
            new(2, "AAPL", "STK", "USD", "SMART", "NASDAQ", "AAPL", "other symbol")
        };

        var result = StockContractSelector.Select("ibm", rows);

        Assert.True(result.Ok);
        Assert.Equal(10, result.Contract!.ConId);
        Assert.Equal("NYSE", result.Contract.PrimaryExchange);
    }

    [Fact]
    public void Nasdaq_beats_nyse_when_both_are_stocks()
    {
        var rows = new List<ContractCandidate>
        {
            new(9, "MSFT", "STK", "USD", "SMART", "NYSE", "MSFT", "nyse"),
            new(8, "MSFT", "STK", "USD", "SMART", "NASDAQ", "MSFT", "nasdaq")
        };

        var result = StockContractSelector.Select("MSFT", rows);
        Assert.Equal(8, result.Contract!.ConId);
    }

    [Fact]
    public void Display_group_string_matches_the_documented_shape()
    {
        Assert.Equal("8314@SMART", DisplayGroupFormat.ForSmart(8314));
        Assert.Equal("265598@SMART", DisplayGroupFormat.ForSmart(265598));
    }

    [Fact]
    public void Settings_round_trip_and_invalid_json_falls_back()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tl-settings-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "settings.json");
        var store = new JsonSettingsStore(path);
        store.Save(new AppSettings
        {
            DisplayGroup = 4,
            Hotkey = "ctrl+alt+s",
            Host = "127.0.0.1",
            Port = 7496,
            ClientId = 77,
            Autostart = true,
            HistorySize = 12,
            Theme = "light"
        });

        var loaded = store.Load();
        Assert.Equal(4, loaded.DisplayGroup);
        Assert.Equal("Ctrl+Alt+S", loaded.Hotkey);
        Assert.Equal(7496, loaded.Port);
        Assert.Equal(77, loaded.ClientId);
        Assert.True(loaded.Autostart);
        Assert.Equal(12, loaded.HistorySize);
        Assert.Equal("light", loaded.Theme);

        File.WriteAllText(path, "{ this is not json");
        var fallback = store.Load();
        Assert.Equal(1, fallback.DisplayGroup);
        Assert.Equal(7497, fallback.Port);
        Assert.Equal("Ctrl+Space", fallback.Hotkey);
    }

    [Fact]
    public void Normalize_repairs_out_of_range_values()
    {
        var normalized = SettingsValidator.Normalize(new AppSettings
        {
            DisplayGroup = 99,
            Port = 0,
            ClientId = -5,
            HistorySize = 0,
            Hotkey = "A",
            Theme = "blue",
            Host = " "
        });

        Assert.Equal(1, normalized.DisplayGroup);
        Assert.Equal(7497, normalized.Port);
        Assert.Equal(77, normalized.ClientId);
        Assert.Equal(30, normalized.HistorySize);
        Assert.Equal("Ctrl+Space", normalized.Hotkey);
        Assert.Equal("system", normalized.Theme);
        Assert.Equal("127.0.0.1", normalized.Host);
    }

    [Fact]
    public void History_is_recent_first_and_autocomplete_matches()
    {
        var path = Path.Combine(Path.GetTempPath(), "tl-hist-" + Guid.NewGuid().ToString("N") + ".json");
        var history = new TickerHistory(3, path);
        history.Remember("ibm");
        history.Remember("AAPL");
        history.Remember("MSFT");
        history.Remember("aapl");
        history.Remember("NVDA");

        Assert.Equal(["NVDA", "AAPL", "MSFT"], history.Items);
        Assert.Equal(["AAPL"], history.Suggest("aa", 5));
        Assert.Equal(["NVDA", "AAPL", "MSFT"], history.Suggest("", 5));

        var reloaded = new TickerHistory(3, path);
        Assert.Equal(["NVDA", "AAPL", "MSFT"], reloaded.Items);

        reloaded.Remember("brk.b");
        Assert.Equal("BRK B", reloaded.Items[0]);
        Assert.Equal(["BRK B"], reloaded.Suggest("brk.b", 5));
    }

    [Fact]
    public void Suggestions_are_keyboard_navigable()
    {
        var history = new TickerHistory(10);
        history.Remember("IBM");
        history.Remember("AAPL");
        history.Remember("AMD");
        var session = new SuggestionSession(history, 1);

        session.SetText("a");
        Assert.Equal(["AMD", "AAPL"], session.Items);
        Assert.Equal(-1, session.SelectedIndex);
        Assert.Equal("a", session.TextForEnter());

        session.Move(1);
        Assert.Equal("AMD", session.TextForEnter());
        session.Move(1);
        Assert.Equal(1, session.SelectedIndex);
        Assert.Equal("AAPL", session.TextForEnter());

        var completed = session.Complete();
        Assert.Equal("AAPL", completed);

        session.SetText("2 a");
        session.Move(1);
        Assert.Equal("2 AMD", session.TextForEnter());
        Assert.StartsWith("2 ", session.Complete());
    }

    [Fact]
    public void Hotkey_requires_a_modifier_and_formats_stably()
    {
        Assert.True(HotkeyParser.TryParse("ctrl+space", out var chord, out _));
        Assert.True(chord.Control);
        Assert.Equal("Space", chord.Key);
        Assert.Equal("Ctrl+Space", HotkeyParser.Format(chord));

        Assert.True(HotkeyParser.TryParse("alt+shift+F5", out var second, out _));
        Assert.Equal("Alt+Shift+F5", HotkeyParser.Format(second));

        Assert.False(HotkeyParser.TryParse("Space", out _, out var error));
        Assert.Equal("modifier", error);
        Assert.False(HotkeyParser.TryParse("Ctrl+Nope", out _, out _));
    }

    [Fact]
    public void Backoff_grows_and_client_id_waits_longer()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), ReconnectBackoff.Delay(0, false));
        Assert.Equal(TimeSpan.FromSeconds(2), ReconnectBackoff.Delay(1, false));
        Assert.Equal(TimeSpan.FromSeconds(4), ReconnectBackoff.Delay(2, false));
        Assert.Equal(TimeSpan.FromSeconds(8), ReconnectBackoff.Delay(3, false));
        Assert.Equal(TimeSpan.FromSeconds(8), ReconnectBackoff.Delay(4, false));
        Assert.Equal(TimeSpan.FromSeconds(8), ReconnectBackoff.Delay(8, false));
        Assert.Equal(TimeSpan.FromSeconds(10), ReconnectBackoff.Delay(0, true));
    }

    [Fact]
    public void Log_file_lives_under_local_app_data()
    {
        var path = LogLocation.FilePath();
        Assert.EndsWith(Path.Combine("TickerLauncher", "logs", "ticker-launcher.log"), path);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (!string.IsNullOrWhiteSpace(local))
            Assert.StartsWith(local, path);
    }

    [Fact]
    public void Log_rolls_when_the_file_grows()
    {
        var dir = Path.Combine(Path.GetTempPath(), "tl-log-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(dir, "app.log");
        using (var log = new RollingFileLog(path, maxBytes: 400, maxFiles: 2))
        {
            for (var i = 0; i < 40; i++)
                log.Info(new string('x', 80));
        }

        Assert.True(File.Exists(path));
        Assert.True(File.Exists(path + ".1"));
    }

    [Fact]
    public void Fluent_palette_meets_wcag_aa_except_disabled()
    {
        foreach (var light in new[] { false, true })
        {
            var s = UiPalette.Surfaces(light);
            var pairs = UiPalette.ButtonStates(light).Concat(UiPalette.SurfaceText(light)).Concat(UiPalette.GroupChips())
                .Append(new UiPalette.Pair("accent", UiPalette.Accent(light), UiPalette.OnAccent(light)));
            foreach (var bg in new[] { s["Background"], s["Card"], s["CardHover"] })
                foreach (var fg in new[] { "Text", "TextSecondary", "TextTertiary", "Danger" })
                    pairs = pairs.Append(new UiPalette.Pair(fg + " on " + bg, bg, s[fg]));
            foreach (var pair in pairs)
            {
                var ratio = UiPalette.Contrast(pair.Background, pair.Foreground);
                Assert.True(ratio >= UiPalette.MinimumContrast, $"{(light ? "light" : "dark")} {pair.State} {pair.Foreground} on {pair.Background} is {ratio:0.00}");
            }
            Assert.DoesNotContain(UiPalette.ButtonStates(light), p => p.State.EndsWith("-disabled"));
            Assert.NotEmpty(UiPalette.DisabledStates(light));
        }
        Assert.Equal("#60CDFF", UiPalette.Accent(false));
        Assert.Equal("#005FB8", UiPalette.Accent(true));
    }

    [Theory]
    [InlineData("system", "system")] [InlineData("SYSTEM", "system")] [InlineData("light", "light")] [InlineData("dark", "dark")] [InlineData("", "system")]
    public void Theme_accepts_system(string raw, string expected) =>
        Assert.Equal(expected, SettingsValidator.Normalize(new AppSettings { Theme = raw }).Theme);

    [Fact]
    public void New_settings_follow_windows_theme() => Assert.Equal("system", new AppSettings().Theme);

    [Theory]
    [InlineData("http://updates.example/feed")]
    [InlineData("ftp://updates.example/feed")]
    [InlineData("https://user:secret@updates.example/feed")]
    [InlineData("relative\\feed")]
    [InlineData(@"\\fileserver\share\feed")]
    [InlineData("//fileserver/share/feed")]
    [InlineData("file://fileserver/share/feed")]
    [InlineData(@"\\?\UNC\fileserver\share\feed")]
    [InlineData(@"\??\UNC\fileserver\share\feed")]
    [InlineData(@"\??\C:\feed")]
    public void Update_override_rejects_insecure_or_ambiguous_sources(string value)
    {
        Assert.False(UpdateFeed.IsAcceptableOverride(value));
        Assert.Equal(UpdateFeed.DefaultRepoUrl, UpdateFeed.Resolve(null, value));
    }

    [Fact]
    public void Update_override_accepts_local_folders_and_https()
    {
        var folder = Path.Combine(Path.GetTempPath(), "tl-feed");
        Assert.Equal(folder, UpdateFeed.Resolve(null, folder));
        Assert.Equal("https://updates.example/feed", UpdateFeed.Resolve(null, " https://updates.example/feed "));
        Assert.True(UpdateFeed.IsAcceptableOverride(new Uri(folder).AbsoluteUri));
    }

    [Fact]
    public void Update_override_given_as_a_file_url_resolves_to_the_folder()
    {
        // Velopack reads a folder path, not a file:// URL.
        var folder = Path.Combine(Path.GetTempPath(), "tl-feed");
        Assert.Equal(folder, UpdateFeed.Resolve(null, new Uri(folder).AbsoluteUri));
    }

    [WindowsFact]
    public void History_survives_a_locked_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tl-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "history.json");
        try
        {
            var history = new TickerHistory(10, path);
            history.Remember("AAPL");
            Assert.Null(history.LastSaveError);

            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                history.Remember("MSFT");
                Assert.NotNull(history.LastSaveError);
            }

            Assert.Equal(["MSFT", "AAPL"], history.Items);
            history.Remember("IBM");
            Assert.Null(history.LastSaveError);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void Log_survives_a_locked_file()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tl-log-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "app.log");
        try
        {
            using var log = new RollingFileLog(path, maxBytes: 256, maxFiles: 2);
            log.Info("first");
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                for (var index = 0; index < 20; index++)
                    log.Info("while locked " + index);
            }

            Assert.True(log.WriteFailures > 0);
            log.Info("after unlock");
            Assert.Contains("after unlock", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [WindowsFact]
    public void Log_keeps_its_old_files_while_the_full_one_cannot_be_rolled()
    {
        var directory = Path.Combine(Path.GetTempPath(), "tl-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "app.log");
        File.WriteAllText(path + ".1", "old one");
        File.WriteAllText(path + ".2", "old two");
        File.WriteAllText(path, new string('x', 300));
        try
        {
            using var log = new RollingFileLog(path, maxBytes: 256, maxFiles: 3);
            // Another process keeps the full file open: appending still works, renaming it does not.
            using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                for (var index = 0; index < 10; index++)
                    log.Info("while held " + index);
            }

            var rolled = Directory.GetFiles(directory, "app.log.*").Select(File.ReadAllText).ToList();
            Assert.Contains("old one", rolled);
            Assert.Contains("old two", rolled);
            Assert.Contains("while held 9", File.ReadAllText(path));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [WindowsFact]
    public void Log_keeps_the_full_file_when_a_roll_stops_halfway()
    {
        // The full file is already moved aside when an older one cannot be shifted (a viewer holds it).
        // The next roll must finish that one, not overwrite it.
        var directory = Path.Combine(Path.GetTempPath(), "tl-log-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "app.log");
        File.WriteAllText(path + ".1", "old one");
        try
        {
            using var log = new RollingFileLog(path, maxBytes: 256, maxFiles: 3, rollRetry: TimeSpan.Zero);
            using (new FileStream(path + ".1", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                for (var index = 0; index < 20; index++)
                    log.Info("line " + index);
            }

            log.Info("line 20");

            var text = string.Concat(Directory.GetFiles(directory).Select(File.ReadAllText));
            for (var index = 0; index <= 20; index++)
                Assert.Contains("line " + index + Environment.NewLine, text);
            Assert.Contains("old one", text);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [WindowsFact]
    public void History_that_cannot_be_read_starts_empty()
    {
        if (!OperatingSystem.IsWindows())
            return; // [WindowsFact] skips it already; this tells the platform analyzer (CA1416)
        var directory = Path.Combine(Path.GetTempPath(), "tl-history-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "history.json");
        File.WriteAllText(path, "[\"AAPL\"]");
        var file = new FileInfo(path);
        var security = file.GetAccessControl();
        var denyRead = new System.Security.AccessControl.FileSystemAccessRule(
            System.Security.Principal.WindowsIdentity.GetCurrent().User!,
            System.Security.AccessControl.FileSystemRights.ReadData,
            System.Security.AccessControl.AccessControlType.Deny);
        security.AddAccessRule(denyRead);
        file.SetAccessControl(security);
        try
        {
            var history = new TickerHistory(10, path);
            Assert.Empty(history.Items);
            history.Remember("MSFT");
        }
        finally
        {
            security.RemoveAccessRule(denyRead);
            file.SetAccessControl(security);
        }

        try
        {
            // Not written over: the old history is back once the file can be read again.
            Assert.Equal(["AAPL"], new TickerHistory(10, path).Items);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task Update_feed_uses_the_private_repo_and_requires_a_token()
    {
        Assert.Equal("https://github.com/rkhakov/ticker-launcher", UpdateFeed.DefaultRepoUrl);
        Assert.Equal(UpdateFeed.DefaultRepoUrl, UpdateFeed.Resolve(null, null));
        Assert.Equal(UpdateFeed.DefaultRepoUrl, UpdateFeed.Resolve("   ", null));
        Assert.Equal("https://github.com/rkhakov/ticker-launcher", UpdateFeed.Resolve("https://github.com/rkhakov/ticker-launcher/", null));
        Assert.False(UpdateFeed.IsAcceptableFeed("https://user:ghp_secret@github.com/rkhakov/ticker-launcher"));
        Assert.False(UpdateFeed.IsAcceptableFeed("http://github.com/rkhakov/ticker-launcher"));
        var labFeed = Path.Combine(Path.GetTempPath(), "feed");
        Assert.Equal(labFeed, UpdateFeed.Resolve("https://github.com/rkhakov/ticker-launcher", labFeed));
        Assert.Equal("Доступна версия 1.0.1 — перезапустить?", UpdateFeed.RestartPrompt("1.0.1"));
        Assert.False(UpdateFeed.ShouldNotify(popupOpen: true));
        Assert.Equal("token ***", UpdateFeed.Redact("token ghp_secret", "ghp_secret"));
        Assert.DoesNotContain("ghp_secret", UpdateFeed.DefaultRepoUrl);
        Assert.Equal(FeedAccess.NoToken, await GitHubFeed.ProbeAsync(UpdateFeed.DefaultRepoUrl, null, new RejectingHandler()));
        Assert.Equal(FeedAccess.BadToken, GitHubFeed.Classify(401, 0));
        Assert.Equal(FeedAccess.NoAccess, GitHubFeed.Classify(403, 0));
        Assert.Equal(FeedAccess.NoAccess, GitHubFeed.Classify(404, 0));
        Assert.Equal(FeedAccess.NoReleases, GitHubFeed.Classify(200, 0));
        Assert.Equal(FeedAccess.Ready, GitHubFeed.Classify(200, 2));
        Assert.DoesNotContain("github_pat_secret", GitHubFeed.Describe(FeedAccess.BadToken));

        var handler = new AuthHandler("github_pat_secretvalue");
        var access = await GitHubFeed.ProbeAsync(UpdateFeed.DefaultRepoUrl, "github_pat_secretvalue", handler);
        Assert.Equal(FeedAccess.NoReleases, access);
        Assert.Equal("Bearer github_pat_secretvalue", handler.Authorization);
        Assert.Contains("application/vnd.github+json", handler.Accept);

        var denied = await GitHubFeed.ProbeAsync(UpdateFeed.DefaultRepoUrl, "github_pat_wrongvalue", handler);
        Assert.Equal(FeedAccess.BadToken, denied);
        Assert.Equal(2, TickerParser.PeekGroup("2 a", 1));
        Assert.Equal(4, TickerParser.PeekGroup("4:", 1));
        Assert.Equal(1, TickerParser.PeekGroup("AAPL", 1));
    }

    private sealed class AuthHandler : HttpMessageHandler
    {
        private readonly string _token;

        public AuthHandler(string token) => _token = token;

        public string? Authorization { get; private set; }

        public string? Accept { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Authorization = request.Headers.Authorization?.ToString();
            Accept = request.Headers.Accept.ToString();
            var status = request.Headers.Authorization?.Parameter == _token
                ? HttpStatusCode.OK
                : HttpStatusCode.Unauthorized;
            var response = new HttpResponseMessage(status);
            if (status == HttpStatusCode.OK)
                response.Content = new StringContent("[]", Encoding.UTF8, "application/json");
            return Task.FromResult(response);
        }
    }

    private sealed class RejectingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("request without a token must not be sent");
    }

    [Theory]
    [InlineData(7497, "paper")]
    [InlineData(7496, "live")]
    [InlineData(4002, "порт 4002")]
    public void ConnectionText_names_account_by_port(int port, string expected) =>
        Assert.Equal(expected, ConnectionText.Account(port));

    [Theory]
    [InlineData(true, false, 7497, "TWS подключена · paper")]
    [InlineData(false, true, 7497, "Подключение к TWS…")]
    [InlineData(false, false, 7497, "Нет соединения с TWS")]
    [InlineData(true, false, 4002, "TWS подключена · порт 4002")]
    public void ConnectionText_footer(bool connected, bool connecting, int port, string expected) =>
        Assert.Equal(expected, ConnectionText.Footer(connected, connecting, port));

    [Theory]
    [InlineData(true, false, 7497, "Подключено · paper 7497")]
    [InlineData(false, true, 7497, "Подключение…")]
    [InlineData(false, false, 7497, "Нет соединения")]
    [InlineData(true, false, 4002, "Подключено · порт 4002")]
    public void ConnectionText_title_pill(bool connected, bool connecting, int port, string expected) =>
        Assert.Equal(expected, ConnectionText.TitlePill(connected, connecting, port));

    private const string PortNotNumber = "Порт должен быть числом. Для paper обычно 7497, для live — 7496.";
    private const string PortRange = "Порт должен быть от 1 до 65535.";

    [Theory]
    [InlineData("7497", true, 7497, "")]
    [InlineData(" 7496 ", true, 7496, "")]
    [InlineData("abc", false, 0, PortNotNumber)]
    [InlineData("0", false, 0, PortRange)]
    [InlineData("70000", false, 0, PortRange)]
    public void SettingsFields_port(string text, bool ok, int value, string error)
    {
        Assert.Equal(ok, SettingsFields.TryPort(text, out var v, out var e));
        Assert.Equal(value, v);
        Assert.Equal(error, e);
    }

    [Theory]
    [InlineData("77", true, 77, "")]
    [InlineData("abc", false, 0, "clientId должен быть числом, по умолчанию 77.")]
    [InlineData("-1", false, 0, "clientId должен быть от 0 до 999999.")]
    [InlineData("1000000", false, 0, "clientId должен быть от 0 до 999999.")]
    public void SettingsFields_client_id(string text, bool ok, int value, string error)
    {
        Assert.Equal(ok, SettingsFields.TryClientId(text, out var v, out var e));
        Assert.Equal(value, v);
        Assert.Equal(error, e);
    }

    [Theory]
    [InlineData("", false, "", "Укажите адрес, обычно 127.0.0.1.")]
    [InlineData(null, false, "", "Укажите адрес, обычно 127.0.0.1.")]
    [InlineData(" 127.0.0.1 ", true, "127.0.0.1", "")]
    public void SettingsFields_host(string? text, bool ok, string value, string error)
    {
        Assert.Equal(ok, SettingsFields.TryHost(text, out var v, out var e));
        Assert.Equal(value, v);
        Assert.Equal(error, e);
    }

    [Theory]
    [InlineData("50", true, 50, "")]
    [InlineData("0", false, 0, "Размер истории — число от 1 до 200.")]
    [InlineData("201", false, 0, "Размер истории — число от 1 до 200.")]
    [InlineData("abc", false, 0, "Размер истории — число от 1 до 200.")]
    public void SettingsFields_history_size(string text, bool ok, int value, string error)
    {
        Assert.Equal(ok, SettingsFields.TryHistorySize(text, out var v, out var e));
        Assert.Equal(value, v);
        Assert.Equal(error, e);
    }

    [Theory]
    [InlineData("", true, "", "")]
    [InlineData("https://example.com/feed.json", true, "https://example.com/feed.json", "")]
    [InlineData("http://x", false, "", "Канал обновлений — адрес https:// без логина и пароля в ссылке.")]
    public void SettingsFields_update_url(string text, bool ok, string value, string error)
    {
        Assert.Equal(ok, SettingsFields.TryUpdateUrl(text, out var v, out var e));
        Assert.Equal(value, v);
        Assert.Equal(error, e);
    }
}
