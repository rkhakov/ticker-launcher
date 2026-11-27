using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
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
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using ComboBox = System.Windows.Controls.ComboBox;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;
using Key = System.Windows.Input.Key;
using ModifierKeys = System.Windows.Input.ModifierKeys;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;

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
    public void Clicking_a_group_dot_saves_the_default_group() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            var section = (DependencyObject)WaitForSection(window, SettingsPage.General);
            var dot = Find<RadioButton>(section, button => AutomationProperties.GetName(button) == "Группа 4")
                ?? throw new InvalidOperationException("no «Группа 4» dot");

            dot.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            Assert.Equal(4, host.Settings.DisplayGroup);
            Assert.Contains("\"displayGroup\": 4", File.ReadAllText(Path.Combine(dir, "settings.json")));
            Assert.True(dot.IsChecked);
            Assert.False(Find<RadioButton>(section, button => AutomationProperties.GetName(button) == "Группа 1")!.IsChecked);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Picking_a_theme_saves_it() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        host.Update(s => s.Theme = "dark");
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            var section = (DependencyObject)WaitForSection(window, SettingsPage.General);
            var themes = FindDescendant<ComboBox>(section) ?? throw new InvalidOperationException("no theme list");
            Assert.Equal("Тёмная", ((ComboBoxItem)themes.SelectedItem).Content);

            themes.SelectedItem = themes.Items.OfType<ComboBoxItem>().Single(item => (string)item.Content == "Как в Windows");

            Assert.Equal("system", host.Settings.Theme);
            Assert.Contains("\"theme\": \"system\"", File.ReadAllText(Path.Combine(dir, "settings.json")));
        }
        finally
        {
            window.Close();
            ThemeManager.Apply("dark");
        }
    });

    [Fact]
    public void History_size_out_of_range_shows_the_error_and_is_not_saved() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            var section = (DependencyObject)WaitForSection(window, SettingsPage.General);
            var box = FindDescendant<NumberBox>(section) ?? throw new InvalidOperationException("no history field");
            Assert.Equal(30d, box.Value);

            Type(box, "250");

            Assert.Equal(30, host.Settings.HistorySize);
            Assert.True(StaStartupTests.FindTextOrNull(section, "Размер истории — число от 1 до 200.")?.IsVisible, "the history error is not shown");

            Type(box, "50");

            Assert.Equal(50, host.Settings.HistorySize);
            Assert.Contains("\"historySize\": 50", File.ReadAllText(Path.Combine(dir, "settings.json")));
            Assert.False(StaStartupTests.FindTextOrNull(section, "Размер истории — число от 1 до 200.")?.IsVisible ?? false, "the history error stayed");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Closing_the_window_applies_a_history_size_still_being_typed() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        TypeAndClose(host, "45");
        Assert.Equal(45, host.Settings.HistorySize);

        TypeAndClose(host, "250");
        Assert.Equal(45, host.Settings.HistorySize);

        // Typed without Enter or Tab: the window closes while the text is still in the field.
        static void TypeAndClose(AppHost host, string text)
        {
            var window = new SettingsWindow(host);
            try
            {
                window.Show();
                var box = FindDescendant<NumberBox>((DependencyObject)WaitForSection(window, SettingsPage.General))
                    ?? throw new InvalidOperationException("no history field");
                box.Text = text;
            }
            finally
            {
                window.Close();
            }
        }
    });

    [Fact]
    public void Recording_a_busy_hotkey_keeps_the_previous_one_and_shows_the_error() => OnWpf(dir =>
    {
        GlobalHotkey? other = null;
        GlobalHotkey? owned = null;
        GlobalHotkey? probe = null;
        SettingsWindow? window = null;
        try
        {
            other = AttachedHotkey("TickerLauncherTestOther");
            Assert.True(other.TryApply(Chord("Ctrl+Alt+F11"), out var otherError), "Ctrl+Alt+F11 is not free on this machine: " + otherError);
            owned = AttachedHotkey("TickerLauncherTestOwned");
            var host = NewHost(dir, owned);
            Assert.True(host.ChangeHotkey(Chord("Ctrl+Alt+F12")).Saved, "Ctrl+Alt+F12 is not free on this machine");
            window = new SettingsWindow(host);
            window.Show();
            var page = (GeneralPage)WaitForSection(window, SettingsPage.General);
            page.Modifiers = () => ModifierKeys.Control | ModifierKeys.Alt;
            var change = Find<System.Windows.Controls.Button>(page, button => AutomationProperties.GetName(button) == "Изменить")
                ?? throw new InvalidOperationException("no «Изменить» button");

            change.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(StaStartupTests.FindTextOrNull(page, "Нажмите сочетание")?.IsVisible, "recording did not start");
            Press(change, Key.F11);

            Assert.Equal("Ctrl+Alt+F12", host.Settings.Hotkey);
            Assert.Equal("Ctrl+Alt+F12", Saved(dir).Hotkey);
            var error = Find<TextBlock>(page, text => text.Text.StartsWith("Горячая клавиша не включилась", StringComparison.Ordinal));
            Assert.True(error?.IsVisible, "the hotkey error is not shown under the hotkey row");
            Pump(); // the key caps are made on the next layout pass
            Assert.True(StaStartupTests.FindTextOrNull(page, "F12")?.IsVisible, "the previous chord is not shown");
            probe = AttachedHotkey("TickerLauncherTestProbe");
            Assert.False(probe.TryApply(Chord("Ctrl+Alt+F12"), out _), "Ctrl+Alt+F12 was released instead of kept");

            // The other program lets go: the same recording now works.
            other.Dispose();
            other = null;
            change.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Press(change, Key.F11);

            Assert.Equal("Ctrl+Alt+F11", host.Settings.Hotkey);
            Assert.Equal("Ctrl+Alt+F11", Saved(dir).Hotkey);
            Assert.False(error!.IsVisible, "the hotkey error stayed after a good recording");
            Pump();
            Assert.True(StaStartupTests.FindTextOrNull(page, "F11")?.IsVisible, "the new chord is not shown");
        }
        finally
        {
            window?.Close();
            probe?.Dispose();
            owned?.Dispose();
            other?.Dispose();
        }
    });

    [Fact]
    public void Recording_gets_F5_although_the_navigation_frame_takes_it() => OnWpf(dir =>
    {
        // The host's hotkey window is not attached, so nothing is registered on this machine.
        var window = new SettingsWindow(NewHost(dir));
        try
        {
            window.Show();
            var page = (GeneralPage)WaitForSection(window, SettingsPage.General);
            page.Modifiers = () => ModifierKeys.Control | ModifierKeys.Alt;
            var change = Find<System.Windows.Controls.Button>(page, button => AutomationProperties.GetName(button) == "Изменить")
                ?? throw new InvalidOperationException("no «Изменить» button");

            change.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Press(change, Key.F5);

            Assert.NotNull(Find<TextBlock>(page, text => text.IsVisible && text.Text == "Горячая клавиша не включилась: Окно горячей клавиши ещё не готово"));
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void ChangeHotkey_that_cannot_be_saved_keeps_the_previous_chord() => OnWpf(dir =>
    {
        GlobalHotkey? owned = null;
        GlobalHotkey? probe = null;
        try
        {
            owned = AttachedHotkey("TickerLauncherTestOwned");
            var host = NewHost(dir, owned);
            Assert.True(host.ChangeHotkey(Chord("Ctrl+Alt+F12")).Saved, "Ctrl+Alt+F12 is not free on this machine");

            SettingsApplyResult result;
            using (File.Open(Path.Combine(dir, "settings.json"), FileMode.Open, FileAccess.Read, FileShare.None))
                result = host.ChangeHotkey(Chord("Ctrl+Alt+F11"));

            Assert.False(result.Saved);
            Assert.StartsWith("Не удалось записать файл настроек", result.Warning);
            Assert.Equal("Ctrl+Alt+F12", host.Settings.Hotkey);
            probe = AttachedHotkey("TickerLauncherTestProbe");
            Assert.False(probe.TryApply(Chord("Ctrl+Alt+F12"), out _), "Ctrl+Alt+F12 was released although the change was not saved");
            Assert.True(probe.TryApply(Chord("Ctrl+Alt+F11"), out var error), "Ctrl+Alt+F11 stayed registered although it was not saved: " + error);
        }
        finally
        {
            probe?.Dispose();
            owned?.Dispose();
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

    private static T? Find<T>(DependencyObject root, Func<T, bool> match) where T : DependencyObject
    {
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T found && match(found))
                return found;
            if (Find(child, match) is { } deeper)
                return deeper;
        }

        return null;
    }

    /// <summary>Types into the field and confirms with Enter (NumberBox reads the text on Enter or when focus leaves).</summary>
    private static void Type(NumberBox box, string text)
    {
        box.Text = text;
        RaiseKey(box, Key.Enter, System.Windows.Input.Keyboard.PreviewKeyUpEvent);
    }

    private static void Press(UIElement target, Key key) => RaiseKey(target, key, System.Windows.Input.Keyboard.PreviewKeyDownEvent);

    private static void RaiseKey(UIElement target, Key key, RoutedEvent routedEvent)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("no presentation source");
        target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = routedEvent
        });
    }

    /// <summary>What the settings file holds (it escapes '+' in the hotkey, so the text is not compared directly).</summary>
    private static AppSettings Saved(string dir) => new JsonSettingsStore(Path.Combine(dir, "settings.json")).Load();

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
        // Rethrown as is: Assert.Null(error?.ToString()) cut the message to a few words.
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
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
