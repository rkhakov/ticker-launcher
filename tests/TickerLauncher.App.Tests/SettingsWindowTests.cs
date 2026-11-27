using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using TickerLauncher.App.Native;
using TickerLauncher.App.Theme;
using TickerLauncher.App.Windows;
using TickerLauncher.App.Windows.Settings;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Ib;
using Wpf.Ui.Controls;
using Xunit;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
public class SettingsWindowTests
{
    [Fact]
    public void ShowPage_selects_the_section_and_reuses_its_instance() => OnWpf(dir =>
    {
        var window = new SettingsWindow(NewHost(dir));
        try
        {
            window.Show();
            WaitForSection(window, SettingsPage.General);
            Assert.Equal(SettingsPage.General, window.CurrentPage);

            window.ShowPage(SettingsPage.Updates);
            Assert.Equal(SettingsPage.Updates, window.CurrentPage);
            var updates = WaitForSection(window, SettingsPage.Updates);
            var navigation = FindDescendant<NavigationView>(window) ?? throw new InvalidOperationException("no NavigationView");
            Assert.Equal("Обновления", ((NavigationViewItem)navigation.SelectedItem!).Content);

            window.ShowPage(SettingsPage.General);
            WaitForSection(window, SettingsPage.General);
            window.ShowPage(SettingsPage.Updates);
            Assert.Same(updates, WaitForSection(window, SettingsPage.Updates));

            // Picking a menu item from outside the window (UI Automation, as a screen reader does).
            var about = navigation.MenuItems.OfType<NavigationViewItem>().Single(item => (string)item.Content == "О программе");
            var peer = UIElementAutomationPeer.CreatePeerForElement(about);
            ((ISelectionItemProvider)peer.GetPattern(PatternInterface.SelectionItem)).Select();
            WaitForSection(window, SettingsPage.About);
            Assert.Equal(SettingsPage.About, window.CurrentPage);

            Assert.NotNull(StaStartupTests.FindTextOrNull(window, "Нет соединения"));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Update_saves_the_changed_copy_and_applies_it() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var before = host.Settings;

        var result = host.Update(s => s.DisplayGroup = 3);

        Assert.True(result.Saved, result.Warning);
        Assert.Equal(3, host.Settings.DisplayGroup);
        Assert.Equal(1, before.DisplayGroup);
        Assert.Contains("\"displayGroup\": 3", File.ReadAllText(Path.Combine(dir, "settings.json")));
    });

    [Fact]
    public void Reactivate_keeps_the_open_section_and_its_content() => OnWpf(dir =>
    {
        var window = new SettingsWindow(NewHost(dir));
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var shown = WaitForSection(window, SettingsPage.Updates);

            window.Reactivate();
            Pump();
            Assert.Equal(SettingsPage.Updates, window.CurrentPage);
            Assert.Same(shown, DisplayedSection(window));

            window.Hide();
            window.Reactivate();
            Pump();
            Assert.True(window.IsVisible);
            Assert.Same(shown, DisplayedSection(window));

            window.WindowState = WindowState.Minimized;
            window.Reactivate();
            Assert.Equal(WindowState.Normal, window.WindowState);
            Assert.Equal(SettingsPage.Updates, window.CurrentPage);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Busy_hotkey_is_reported_and_the_previous_chord_keeps_working() => OnWpf(dir =>
    {
        GlobalHotkey? other = null;
        GlobalHotkey? owned = null;
        GlobalHotkey? probe = null;
        try
        {
            other = AttachedHotkey("TickerLauncherTestOther");
            Assert.True(other.TryApply(Chord("Ctrl+Alt+F11"), out var otherError), "Ctrl+Alt+F11 is not free on this machine: " + otherError);
            owned = AttachedHotkey("TickerLauncherTestOwned");
            Assert.True(owned.TryApply(Chord("Ctrl+Alt+F12"), out var ownedError), "Ctrl+Alt+F12 is not free on this machine: " + ownedError);
            var host = NewHost(dir, owned);

            var result = host.Update(s => s.Hotkey = "Ctrl+Alt+F11");

            Assert.Contains("горячая клавиша не включилась", result.Warning);
            probe = AttachedHotkey("TickerLauncherTestProbe");
            Assert.False(probe.TryApply(Chord("Ctrl+Alt+F12"), out _), "Ctrl+Alt+F12 was released instead of restored");
        }
        finally
        {
            probe?.Dispose();
            owned?.Dispose();
            other?.Dispose();
        }
    });

    [Fact]
    public void Report_shows_saved_briefly_and_keeps_problems_visible() => OnWpf(dir =>
    {
        var window = new SettingsWindow(NewHost(dir));
        try
        {
            window.Show();
            Pump();
            var saved = (UIElement)window.FindName("SavedNote");
            var problem = (InfoBar)window.FindName("Problem");

            window.Report(new SettingsApplyResult(true, ""));
            Pump();
            Assert.True(saved.IsVisible);
            Assert.NotNull(StaStartupTests.FindTextOrNull(saved, "Сохранено"));
            Assert.False(problem.IsOpen);
            var started = DateTime.UtcNow;
            WaitUntil(() => !saved.IsVisible, TimeSpan.FromSeconds(4), "the saved note to hide");
            Assert.True(DateTime.UtcNow - started > TimeSpan.FromSeconds(1.5), "the saved note hid too early");

            window.Report(new SettingsApplyResult(true, "автозапуск: нет доступа"));
            Assert.True(problem.IsOpen);
            Assert.Equal(InfoBarSeverity.Warning, problem.Severity);
            Assert.Equal("автозапуск: нет доступа", problem.Message);

            window.Report(new SettingsApplyResult(false, "Не удалось записать файл настроек: диск занят"));
            Pump();
            Assert.True(problem.IsOpen);
            Assert.Equal(InfoBarSeverity.Error, problem.Severity);
            Assert.Equal("Не удалось записать файл настроек: диск занят", problem.Message);
            Assert.False(saved.IsVisible);

            window.Report(new SettingsApplyResult(true, ""));
            Assert.False(problem.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Window_frame_follows_the_app_theme() => OnWpf(dir =>
    {
        ThemeManager.Apply("dark");
        // In the app the main window is the ticker popup; WPF-UI re-tints only the main window.
        var app = System.Windows.Application.Current;
        var mainWindow = app.MainWindow;
        app.MainWindow = new Window();
        var window = new SettingsWindow(NewHost(dir));
        try
        {
            window.Show();
            var handle = new WindowInteropHelper(window).Handle;
            if (DarkFrame(handle) is null)
                return; // No DWM in this session: nothing to check.

            ThemeManager.Apply("light");
            Assert.False(DarkFrame(handle), "the window frame stayed dark after switching to the light theme");
            ThemeManager.Apply("dark");
            Assert.True(DarkFrame(handle), "the window frame stayed light after switching to the dark theme");
        }
        finally
        {
            window.Close();
            app.MainWindow.Close();
            app.MainWindow = mainWindow;
        }
    });

    internal static AppHost NewHost(string dir, GlobalHotkey? hotkey = null) =>
        new(new AppSettings(),
            new JsonSettingsStore(Path.Combine(dir, "settings.json")),
            new TickerHistory(10),
            new RollingFileLog(Path.Combine(dir, "log.txt")),
            new TwConnection(new TwConnectionOptions { Port = 1, ConnectTimeout = TimeSpan.FromMilliseconds(200) }),
            hotkey ?? new GlobalHotkey())
        {
            // Never touch the real Run key of the person running the tests.
            ApplyAutostart = _ => { }
        };

    /// <summary>Shows the section, then waits until the navigation frame displays it with its entrance animation finished.</summary>
    internal static object WaitForSection(SettingsWindow window, SettingsPage page)
    {
        var section = window.Section(page);
        WaitUntil(() => ReferenceEquals(DisplayedSection(window), section) && Settled(section), TimeSpan.FromSeconds(5), page + " section");
        return section;
    }

    internal static object? DisplayedSection(SettingsWindow window) => FindDescendant<NavigationViewContentPresenter>(window)?.Content;

    internal static void Pump() => Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.ContextIdle);

    internal static void WaitUntil(Func<bool> condition, TimeSpan timeout, string what)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
                throw new TimeoutException("timed out waiting for " + what);
            var frame = new DispatcherFrame();
            var timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(25) };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                frame.Continue = false;
            };
            timer.Start();
            Dispatcher.PushFrame(frame);
        }
    }

    internal static T? FindDescendant<T>(DependencyObject root) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T found)
                return found;
            if (FindDescendant<T>(child) is { } deeper)
                return deeper;
        }

        return null;
    }

    private static bool Settled(UIElement section) =>
        section.IsVisible
        && section.Opacity >= 0.999
        && section.RenderTransform is not TranslateTransform { Y: > 0.01 };

    private static void OnWpf(Action<string> test)
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);
                var dir = Path.Combine(Path.GetTempPath(), "tl-settings-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                test(dir);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }, TimeSpan.FromSeconds(45)), "settings window test hung");
        Assert.Null(error?.ToString());
    }

    private static GlobalHotkey AttachedHotkey(string name)
    {
        var source = new HwndSource(new HwndSourceParameters(name)
        {
            Width = 1,
            Height = 1,
            WindowStyle = unchecked((int)0x80000000) // WS_POPUP
        });
        var hotkey = new GlobalHotkey();
        hotkey.Attach(source); // Dispose of the hotkey disposes the window too.
        return hotkey;
    }

    private static HotkeyChord Chord(string text) =>
        HotkeyParser.TryParse(text, out var chord, out var error) ? chord : throw new ArgumentException(error, nameof(text));

    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE of the window, or null when DWM cannot be asked.</summary>
    private static bool? DarkFrame(IntPtr handle)
    {
        const int UseImmersiveDarkMode = 20;
        return DwmGetWindowAttribute(handle, UseImmersiveDarkMode, out var value, sizeof(int)) == 0 ? value != 0 : null;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
}
