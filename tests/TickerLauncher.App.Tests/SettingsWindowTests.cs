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
using TickerLauncher.App.Updates;
using TickerLauncher.App.Windows;
using TickerLauncher.App.Windows.Settings;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Text;
using TickerLauncher.Core.Updates;
using TickerLauncher.Ib;
using Wpf.Ui.Controls;
using Xunit;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using ComboBox = System.Windows.Controls.ComboBox;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;
using Key = System.Windows.Input.Key;
using ModifierKeys = System.Windows.Input.ModifierKeys;
using PasswordBox = System.Windows.Controls.PasswordBox;
using RadioButton = System.Windows.Controls.RadioButton;
using TextBlock = System.Windows.Controls.TextBlock;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
public class SettingsWindowTests
{
    // Looks like a GitHub key to UpdateFeed.NormalizeToken; it is never sent anywhere.
    private static readonly string TestToken = "ghp_" + new string('x', 36);
    private const string NoTokenHint = "Без токена обновления не проверяются. Токен хранится зашифрованным для текущего пользователя Windows и в журнал не пишется.";
    private const string SavedTokenHint = "Токен сохранён. Поле его не показывает. Новый ключ заменит сохранённый после «Сохранить токен».";
    private const string ChannelError = "Канал обновлений — адрес https:// без логина и пароля в ссылке.";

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
    public void Update_runs_only_the_steps_whose_value_changed() => OnWpf(dir =>
    {
        var original = ThemeManager.SystemIsDark;
        try
        {
            var autostart = new List<bool>();
            var historyFile = Path.Combine(dir, "history.json");
            // The hotkey window is not attached: a hotkey step that runs reports «горячая клавиша не включилась».
            var host = NewHost(dir, applyAutostart: autostart.Add, history: new TickerHistory(30, historyFile));
            var systemDark = true;
            ThemeManager.SystemIsDark = () => systemDark;
            ThemeManager.Apply(host.Settings.Theme); // as App does at startup: «Как в Windows», Windows dark
            Assert.False(ThemeManager.AppliedLight);
            // Windows turns light; only a theme step that runs again would pick it up.
            systemDark = false;

            var result = host.Update(s => s.DisplayGroup = 3);

            Assert.True(result.Saved);
            Assert.Equal(3, host.Settings.DisplayGroup);
            Assert.Empty(autostart);
            Assert.False(ThemeManager.AppliedLight, "the theme was applied again for a group change");
            Assert.False(File.Exists(historyFile), "the history file was rewritten for a group change");
            Assert.Equal("", result.Warning); // the hotkey was not registered again

            // A step whose value changed still runs, and only that one.
            host.Update(s => s.Autostart = true);
            Assert.Equal(new[] { true }, autostart);
            host.Update(s => s.Theme = "light");
            Assert.True(ThemeManager.AppliedLight);
            host.Update(s => s.HistorySize = 40);
            Assert.True(File.Exists(historyFile), "a new history size was not applied");
            Assert.Contains("горячая клавиша не включилась", host.Update(s => s.Hotkey = "Ctrl+Alt+F10").Warning);
            Assert.Equal(new[] { true }, autostart);

            // «Как в Windows» still follows Windows.
            host.Update(s => s.Theme = "system");
            Assert.True(ThemeManager.AppliedLight);
            systemDark = true;
            ThemeManager.ReapplyIfSystem();
            Assert.False(ThemeManager.AppliedLight);
        }
        finally
        {
            ThemeManager.SystemIsDark = original;
            ThemeManager.Apply("dark");
        }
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
    public void History_size_is_not_applied_when_focus_leaves_the_window() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            var section = (DependencyObject)WaitForSection(window, SettingsPage.General);
            var box = FindDescendant<NumberBox>(section) ?? throw new InvalidOperationException("no history field");
            box.Text = "4"; // on the way to 45

            LeaveWindow(box);

            Assert.Equal(30, host.Settings.HistorySize);
            Assert.False(File.Exists(Path.Combine(dir, "settings.json")), "a half-typed history size was saved");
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
    public void Closing_the_window_applies_a_port_still_being_typed() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        Assert.Equal(7497, host.Settings.Port);

        TypePortAndClose(host, "7496");
        Assert.Equal(7496, host.Settings.Port);
        Assert.Equal(7496, Saved(dir).Port);

        TypePortAndClose(host, "abc");
        Assert.Equal(7496, host.Settings.Port);
        Assert.Equal(7496, Saved(dir).Port);
        // The window logs and swallows what a section throws while closing; nothing may be logged.
        var log = Path.Combine(dir, "log.txt");
        Assert.False(File.Exists(log) && File.ReadAllText(log).Contains("settings commit"), "committing the typed port threw");

        // Typed without Enter or Tab: the window closes while the text is still in the field.
        static void TypePortAndClose(AppHost host, string text)
        {
            var window = new SettingsWindow(host);
            try
            {
                window.Show();
                window.ShowPage(SettingsPage.Connection);
                var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
                var before = host.Settings.Port;
                Choice(section, "Другой порт").IsChecked = true;
                Field(section, "Порт").Text = text;
                Assert.Equal(before, host.Settings.Port); // nothing is applied (and TWS not reconnected) while typing
            }
            finally
            {
                window.Close();
            }
        }
    });

    [Fact]
    public void Picking_live_saves_port_7496_and_shows_the_warning() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Connection);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
            var warning = Find<InfoBar>(section, bar => bar.Message == "Сначала проверьте всё на paper.")
                ?? throw new InvalidOperationException("no live warning");
            Assert.True(Choice(section, "Paper (7497)").IsChecked);
            Assert.False(warning.IsOpen);

            Choice(section, "Live (7496)").IsChecked = true;

            Assert.True(warning.IsOpen);
            Assert.Equal(7496, host.Settings.Port);
            Assert.Equal(7496, Saved(dir).Port);

            Choice(section, "Paper (7497)").IsChecked = true;

            Assert.False(warning.IsOpen);
            Assert.Equal(7497, host.Settings.Port);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Address_and_clientId_apply_on_enter_or_focus_loss_and_wrong_values_show_the_error() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Connection);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
            (Find<CardExpander>(section, _ => true) ?? throw new InvalidOperationException("no «Дополнительно» card")).IsExpanded = true;
            Pump();
            var address = Field(section, "Адрес");
            var clientId = Field(section, "clientId");
            Assert.Equal("127.0.0.1", address.Text);
            Assert.Equal("77", clientId.Text);

            address.Text = " ";
            Press(address, Key.Enter);
            Assert.Equal("127.0.0.1", host.Settings.Host);
            Assert.True(StaStartupTests.FindTextOrNull(section, "Укажите адрес, обычно 127.0.0.1.")?.IsVisible, "the address error is not shown");

            address.Text = "localhost";
            Press(address, Key.Enter);
            Assert.Equal("localhost", host.Settings.Host);
            Assert.Equal("localhost", Saved(dir).Host);
            Assert.False(StaStartupTests.FindTextOrNull(section, "Укажите адрес, обычно 127.0.0.1.")?.IsVisible ?? false, "the address error stayed");

            clientId.Text = "1000000";
            MoveFocus(clientId, address);
            Assert.Equal(77, host.Settings.ClientId);
            Assert.True(StaStartupTests.FindTextOrNull(section, "clientId должен быть от 0 до 999999.")?.IsVisible, "the clientId error is not shown");

            clientId.Text = "12";
            LeaveWindow(clientId);
            Assert.Equal(77, host.Settings.ClientId);
            MoveFocus(clientId, address);
            Assert.Equal(12, host.Settings.ClientId);
            Assert.Equal(12, Saved(dir).ClientId);
            Assert.False(StaStartupTests.FindTextOrNull(section, "clientId должен быть от 0 до 999999.")?.IsVisible ?? false, "the clientId error stayed");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Port_is_applied_only_when_focus_moves_within_the_window() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var popup = new LauncherWindow(host);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Connection);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
            var other = Choice(section, "Другой порт");
            other.IsChecked = true;
            var port = Field(section, "Порт");
            port.Text = "749"; // half of 7497

            LeaveWindow(port);
            LeaveWindow(port, (IInputElement)popup.FindName("Input"));

            Assert.Equal(7497, host.Settings.Port);
            Assert.False(File.Exists(Path.Combine(dir, "settings.json")), "a half-typed port was saved");
            Assert.Equal("749", port.Text);

            port.Text = "4002";
            MoveFocus(port, other);

            Assert.Equal(4002, host.Settings.Port);
            Assert.Equal(4002, Saved(dir).Port);
        }
        finally
        {
            window.Close();
            popup.Close();
        }
    });

    [Fact]
    public void Arrow_keys_in_the_account_group_move_focus_and_never_pick_live() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.Activate();
            window.ShowPage(SettingsPage.Connection);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
            var paper = Choice(section, "Paper (7497)");
            var live = Choice(section, "Live (7496)");
            var other = Choice(section, "Другой порт");
            Assert.True(paper.IsChecked);
            Assert.Equal(7497, host.Settings.Port);
            System.Windows.Input.Keyboard.Focus(paper);
            Pump();
            Assert.True(paper.IsKeyboardFocused, "keyboard focus did not reach «Paper (7497)»; focused: " + System.Windows.Input.Keyboard.FocusedElement);

            // ↓ twice as the keyboard sends it. (The section's scroll viewer takes arrow keys, so today focus stays put.)
            PressOnFocused(Key.Down);
            Pump();
            PressOnFocused(Key.Down);
            Pump();
            AssertStillPaper();

            // ↓ twice as keyboard navigation moves focus: Paper → Live → past it.
            Assert.True(paper.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Down)));
            Pump();
            Assert.Same(live, System.Windows.Input.Keyboard.FocusedElement);
            Assert.True(live.MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Down)));
            Pump();
            Assert.NotSame(live, System.Windows.Input.Keyboard.FocusedElement);
            AssertStillPaper();

            void AssertStillPaper()
            {
                Assert.Equal(7497, host.Settings.Port);
                Assert.True(paper.IsChecked);
                Assert.False(live.IsChecked);
                Assert.False(other.IsChecked);
                Assert.False(File.Exists(Path.Combine(dir, "settings.json")), "an arrow key saved a port");
            }
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Status_card_shows_the_last_connection_error_in_plain_words() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Connection);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
            Assert.True(StaStartupTests.FindTextOrNull(section, "Нет соединения с TWS")?.IsVisible, "no connection state in the status card");
            Assert.True(StaStartupTests.FindTextOrNull(section, "Адрес 127.0.0.1, порт 7497")?.IsVisible, "no address in the status card");

            // Nothing listens on port 1. StateChanged comes from a pool thread.
            host.Connection.Start();

            WaitUntil(() =>
                host.Connection.LastConnectError != LaunchError.None
                && StaStartupTests.FindTextOrNull(section, UserText.For(host.Connection.LastConnectError, host.Connection.LastConnectDetail))?.IsVisible == true,
                TimeSpan.FromSeconds(10),
                "the connection error in the status card");
        }
        finally
        {
            window.Close();
            host.Connection.StopAsync().GetAwaiter().GetResult();
        }
    });

    [Fact]
    public void Self_test_without_tws_reports_no_connection() => OnWpf(dir =>
    {
        var host = NewHost(dir, connection: new TwConnection(new TwConnectionOptions
        {
            Port = 1,
            ConnectTimeout = TimeSpan.FromMilliseconds(100),
            RequestTimeout = TimeSpan.FromMilliseconds(100)
        }));
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Connection);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Connection);
            var test = Find<System.Windows.Controls.Button>(section, button => button.Content as string == "Проверить соединение")
                ?? throw new InvalidOperationException("no «Проверить соединение» button");

            test.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

            Assert.False(test.IsEnabled, "the button stays enabled while the check runs");
            var result = Find<InfoBar>(section, bar => bar.Message?.StartsWith("Проверяю TWS", StringComparison.Ordinal) == true)
                ?? throw new InvalidOperationException("no progress message");
            Assert.True(result.IsOpen);
            WaitUntil(() => test.IsEnabled, TimeSpan.FromSeconds(5), "the check to finish");
            Assert.Equal("Соединения нет. Нет соединения с TWS\nЗаявки не отправлялись.", result.Message);
            Assert.Equal(InfoBarSeverity.Error, result.Severity);
            Assert.True(result.IsOpen);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Saving_a_token_that_is_not_a_github_key_shows_the_error_and_stores_nothing() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Updates);
            var box = TokenBox(section);

            box.Password = "short";
            Click(Button(section, "Сохранить токен"));

            Assert.True(StaStartupTests.FindTextOrNull(section, "Токен не похож на ключ GitHub.")?.IsVisible, "the token error is not shown");
            Assert.Equal("", host.Settings.UpdateTokenProtected);
            Assert.False(File.Exists(Path.Combine(dir, "settings.json")), "a wrong token was saved");

            box.Password = TestToken;
            Click(Button(section, "Сохранить токен"));

            Assert.NotEqual("", host.Settings.UpdateTokenProtected);
            Assert.False(StaStartupTests.FindTextOrNull(section, "Токен не похож на ключ GitHub.")?.IsVisible ?? false, "the token error stayed");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Saving_a_token_stores_it_protected_and_deleting_clears_it() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Updates);
            var box = TokenBox(section);
            Assert.True(StaStartupTests.FindTextOrNull(section, NoTokenHint)?.IsVisible, "no hint for a missing token");

            box.Password = TestToken;
            // Focus leaving the field saves nothing: the token has its own button.
            MoveFocus(box, Button(section, "Сохранить токен"));
            Assert.Equal("", host.Settings.UpdateTokenProtected);
            Click(Button(section, "Сохранить токен"));

            Assert.NotEqual("", host.Settings.UpdateTokenProtected);
            Assert.Equal(TestToken, TokenVault.Unprotect(host.Settings.UpdateTokenProtected));
            Assert.Equal(host.Settings.UpdateTokenProtected, Saved(dir).UpdateTokenProtected);
            Assert.DoesNotContain(TestToken, File.ReadAllText(Path.Combine(dir, "settings.json")));
            Assert.Equal("", box.Password);
            Assert.True(StaStartupTests.FindTextOrNull(section, SavedTokenHint)?.IsVisible, "no hint for a saved token");

            Click(Button(section, "Удалить токен"));

            Assert.Equal("", host.Settings.UpdateTokenProtected);
            Assert.Equal("", Saved(dir).UpdateTokenProtected);
            Assert.True(StaStartupTests.FindTextOrNull(section, NoTokenHint)?.IsVisible, "the hint still says a token is saved");
            var log = Path.Combine(dir, "log.txt");
            Assert.False(File.Exists(log) && File.ReadAllText(log).Contains(TestToken, StringComparison.Ordinal), "the token reached the log");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Update_channel_applies_on_enter_focus_loss_or_close_and_rejects_http() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        host.Update(s => s.UpdateUrl = "https://example.com/feed");
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Updates);
            (Find<CardExpander>(section, _ => true) ?? throw new InvalidOperationException("no «Дополнительно» card")).IsExpanded = true;
            Pump();
            var channel = Field(section, "Канал обновлений");
            Assert.Equal("https://example.com/feed", channel.Text);

            channel.Text = "http://x";
            Press(channel, Key.Enter);

            Assert.Equal("https://example.com/feed", host.Settings.UpdateUrl);
            Assert.Equal("https://example.com/feed", Saved(dir).UpdateUrl);
            Assert.True(StaStartupTests.FindTextOrNull(section, ChannelError)?.IsVisible, "the channel error is not shown");

            channel.Text = "";
            MoveFocus(channel, Button(section, "Проверить обновления"));

            Assert.Equal("", host.Settings.UpdateUrl);
            Assert.Equal("", Saved(dir).UpdateUrl);
            Assert.False(StaStartupTests.FindTextOrNull(section, ChannelError)?.IsVisible ?? false, "the channel error stayed");
        }
        finally
        {
            window.Close();
        }

        // Typed without Enter or Tab: the window closes while the text is still in the field.
        var again = new SettingsWindow(host);
        try
        {
            again.Show();
            again.ShowPage(SettingsPage.Updates);
            var section = (DependencyObject)WaitForSection(again, SettingsPage.Updates);
            (Find<CardExpander>(section, _ => true) ?? throw new InvalidOperationException("no «Дополнительно» card")).IsExpanded = true;
            Pump();
            Field(section, "Канал обновлений").Text = "https://example.com/other";
        }
        finally
        {
            again.Close();
        }

        Assert.Equal("https://example.com/other", host.Settings.UpdateUrl);
        Assert.Equal("https://example.com/other", Saved(dir).UpdateUrl);
    });

    [Fact]
    public void Update_channel_is_applied_only_when_focus_moves_within_the_window() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        host.Update(s => s.UpdateUrl = "https://example.com/feed");
        var popup = new LauncherWindow(host);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Updates);
            (Find<CardExpander>(section, _ => true) ?? throw new InvalidOperationException("no «Дополнительно» card")).IsExpanded = true;
            Pump();
            var channel = Field(section, "Канал обновлений");
            channel.Text = "https://example.com/fe";

            LeaveWindow(channel);
            LeaveWindow(channel, (IInputElement)popup.FindName("Input"));

            Assert.Equal("https://example.com/feed", host.Settings.UpdateUrl);
            Assert.Equal("https://example.com/feed", Saved(dir).UpdateUrl);

            channel.Text = "https://example.com/other";
            MoveFocus(channel, Button(section, "Проверить обновления"));

            Assert.Equal("https://example.com/other", host.Settings.UpdateUrl);
            Assert.Equal("https://example.com/other", Saved(dir).UpdateUrl);
        }
        finally
        {
            window.Close();
            popup.Close();
        }
    });

    [Fact]
    public void Updates_section_shows_the_version_and_follows_the_update_state() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var checks = 0;
        var restarts = 0;
        host.UpdateCheckRequested += () => checks++;
        host.RestartForUpdateRequested += () => restarts++;
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.Updates);
            var restart = Button(section, "Перезапустить");
            Assert.True(StaStartupTests.FindTextOrNull(section, "Версия " + AppVersion.Display)?.IsVisible, "no version");
            // A new host has no token, so it starts with the no-token state.
            Assert.Equal(GitHubFeed.Describe(FeedAccess.NoToken), host.UpdateState);
            Assert.True(StaStartupTests.FindTextOrNull(section, host.UpdateState)?.IsVisible, "no update state");
            Assert.False(restart.IsVisible);

            Click(Button(section, "Проверить обновления"));
            Assert.Equal(1, checks);

            host.ShowUpdateDownloaded("1.2.3");
            Assert.Equal("Скачана версия 1.2.3 — перезапустить", host.UpdateState);
            Assert.True(StaStartupTests.FindTextOrNull(section, "Скачана версия 1.2.3 — перезапустить")?.IsVisible, "the downloaded version is not shown");
            Assert.True(restart.IsVisible, "no restart button for a downloaded update");
            Click(restart);
            Assert.Equal(1, restarts);

            host.ClearUpdateDownloaded();
            host.ShowUpdateNote("Обновлений нет");
            Assert.True(StaStartupTests.FindTextOrNull(section, "Обновлений нет")?.IsVisible, "the state did not change");
            Assert.False(restart.IsVisible, "the restart button stayed without a downloaded update");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Updates_section_shows_a_running_check_and_then_that_the_version_is_the_latest() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        var check = new TaskCompletionSource();
        host.UpdateCheckRequested += () => _ = host.ShowUpdateCheckAsync(check.Task);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (FrameworkElement)WaitForSection(window, SettingsPage.Updates);
            var button = Button(section, "Проверить обновления");
            var ring = Assert.IsType<ProgressRing>(section.FindName("CheckRing"));
            var mark = Assert.IsType<SymbolIcon>(section.FindName("UpToDateIcon"));
            Assert.False(ring.IsVisible, "the ring is there without a check");
            Assert.False(mark.IsVisible, "the mark is there before a check");

            Click(button);
            Pump();
            Assert.True(ring.IsVisible, "no ring during the check");
            Assert.True(ring.IsIndeterminate, "the ring is blank: it does not turn");
            Assert.False(button.IsEnabled, "the button can start a second check");
            Assert.True(StaStartupTests.FindTextOrNull(section, "Проверяю обновления…")?.IsVisible, "no text about the check");

            // The note usually comes before the end of the check, but either order is possible.
            host.ShowUpdateNote("Обновлений нет. Установлена последняя версия 1.0.0", upToDate: true);
            Assert.False(mark.IsVisible, "the mark is there while the check still runs");
            check.SetResult();
            WaitUntil(() => !host.IsCheckingForUpdates, TimeSpan.FromSeconds(5), "the check to end");
            Pump();
            Assert.False(ring.IsVisible, "the ring stayed after the check");
            Assert.False(ring.IsIndeterminate, "the hidden ring still turns");
            Assert.True(button.IsEnabled, "the button stayed disabled");
            Assert.True(mark.IsVisible, "no mark for the latest version");
            Assert.True(StaStartupTests.FindTextOrNull(section, "Обновлений нет. Установлена последняя версия 1.0.0")?.IsVisible, "no text about the latest version");

            host.ShowUpdateNote("Не удалось проверить обновления.");
            Pump();
            Assert.False(mark.IsVisible, "the mark stayed after a failed check");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void Updates_section_opened_during_a_check_shows_it() => OnWpf(dir =>
    {
        var host = NewHost(dir);
        _ = host.ShowUpdateCheckAsync(new TaskCompletionSource().Task);
        var window = new SettingsWindow(host);
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.Updates);
            var section = (FrameworkElement)WaitForSection(window, SettingsPage.Updates);

            Assert.True(Assert.IsType<ProgressRing>(section.FindName("CheckRing")).IsVisible, "no ring for the running check");
            Assert.False(Button(section, "Проверить обновления").IsEnabled, "the button can start a second check");
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void About_section_shows_the_version_the_log_folder_and_the_readme_link() => OnWpf(dir =>
    {
        var window = new SettingsWindow(NewHost(dir));
        try
        {
            window.Show();
            window.ShowPage(SettingsPage.About);
            var section = (DependencyObject)WaitForSection(window, SettingsPage.About);

            Assert.True(StaStartupTests.FindTextOrNull(section, "Версия " + AppVersion.Display)?.IsVisible, "no version");
            Assert.True(StaStartupTests.FindTextOrNull(section, "Только TWS. Заявки не отправляются.")?.IsVisible, "no «Только TWS» line");
            Assert.True(StaStartupTests.FindTextOrNull(section, LogLocation.DirectoryPath())?.IsVisible, "no log folder path");
            // Neither is clicked: one opens Explorer, the other a browser.
            Assert.True(Button(section, "Открыть папку журнала").IsVisible);
            var readme = Find<HyperlinkButton>(section, link => link.Content as string == "README")
                ?? throw new InvalidOperationException("no README link");
            Assert.Equal("https://github.com/rkhakov/ticker-launcher#readme", readme.NavigateUri);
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

    internal static AppHost NewHost(string dir, GlobalHotkey? hotkey = null, TwConnection? connection = null, Action<bool>? applyAutostart = null, TickerHistory? history = null, Func<string, CancellationToken, Task<LaunchResult>>? launch = null, Func<string, string>? protectToken = null) =>
        new(new AppSettings(),
            new JsonSettingsStore(Path.Combine(dir, "settings.json")),
            history ?? new TickerHistory(10),
            new RollingFileLog(Path.Combine(dir, "log.txt")),
            connection ?? new TwConnection(new TwConnectionOptions { Port = 1, ConnectTimeout = TimeSpan.FromMilliseconds(200) }),
            hotkey ?? new GlobalHotkey())
        {
            // Never touch the real Run key of the person running the tests.
            ApplyAutostart = applyAutostart ?? (_ => { }),
            LaunchOverride = launch,
            ProtectToken = protectToken ?? TokenVault.Protect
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

    internal static void Press(UIElement target, Key key) => RaiseKey(target, key, System.Windows.Input.Keyboard.PreviewKeyDownEvent);

    /// <summary>What WPF raises on a field when keyboard focus moves to another element of the same window (Tab, a click).</summary>
    private static void MoveFocus(UIElement field, IInputElement to) => RaiseLostFocus(field, to);

    /// <summary>
    /// What WPF raises on a field when its window loses activation while the field keeps logical focus:
    /// Alt+Tab to TWS or a TWS dialog (no new focus in this app, <paramref name="to"/> null), or the
    /// ticker popup opened by the hotkey (focus in another window of the app).
    /// </summary>
    private static void LeaveWindow(UIElement field, IInputElement? to = null) => RaiseLostFocus(field, to);

    private static void RaiseLostFocus(UIElement field, IInputElement? to) =>
        field.RaiseEvent(new System.Windows.Input.KeyboardFocusChangedEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, 0, field, to)
        {
            RoutedEvent = System.Windows.Input.Keyboard.LostKeyboardFocusEvent
        });

    /// <summary>
    /// A key pressed on the element with keyboard focus, sent through the input manager as the keyboard
    /// sends it: PreviewKeyDown, then KeyDown on the focused element and its parents, then keyboard navigation.
    /// </summary>
    private static void PressOnFocused(Key key)
    {
        var focused = System.Windows.Input.Keyboard.FocusedElement as Visual ?? throw new InvalidOperationException("nothing has keyboard focus");
        var source = PresentationSource.FromVisual(focused) ?? throw new InvalidOperationException("no presentation source");
        foreach (var routed in new[] { System.Windows.Input.Keyboard.PreviewKeyDownEvent, System.Windows.Input.Keyboard.PreviewKeyUpEvent })
        {
            System.Windows.Input.InputManager.Current.ProcessInput(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, Environment.TickCount, key)
            {
                RoutedEvent = routed
            });
        }
    }

    private static RadioButton Choice(DependencyObject section, string content) =>
        Find<RadioButton>(section, button => button.Content as string == content)
        ?? throw new InvalidOperationException("no «" + content + "» choice");

    private static Wpf.Ui.Controls.TextBox Field(DependencyObject section, string name) =>
        Find<Wpf.Ui.Controls.TextBox>(section, box => AutomationProperties.GetName(box) == name)
        ?? throw new InvalidOperationException("no «" + name + "» field");

    private static PasswordBox TokenBox(DependencyObject section) =>
        Find<PasswordBox>(section, box => AutomationProperties.GetName(box) == "Токен GitHub")
        ?? throw new InvalidOperationException("no «Токен GitHub» field");

    private static System.Windows.Controls.Button Button(DependencyObject section, string content) =>
        Find<System.Windows.Controls.Button>(section, button => button.Content as string == content)
        ?? throw new InvalidOperationException("no «" + content + "» button");

    private static void Click(ButtonBase button) => button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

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

    internal static void OnWpf(Action<string> test)
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            var previous = SynchronizationContext.Current;
            // As in the app, where handlers run inside the dispatcher: an await in a handler resumes on this thread.
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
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
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previous);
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
