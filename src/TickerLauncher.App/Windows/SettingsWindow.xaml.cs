using System.Windows;
using System.Windows.Input;
using TickerLauncher.App.Theme;
using TickerLauncher.App.Updates;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Updates;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Text;
using TickerLauncher.Core.Theme;
using TickerLauncher.Ib;

namespace TickerLauncher.App.Windows;

public partial class SettingsWindow : Window
{
    private readonly AppHost _host;
    private bool _captureHotkey;
    private int _group = 1;

    public SettingsWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        ThemeBox.Items.Add("Тёмная");
        ThemeBox.Items.Add("Светлая");
        HotkeyBox.PreviewKeyDown += OnHotkeyPreview;
        LoadFrom(host.Settings);
        host.Connection.DisplayGroupsChanged += OnGroupsChanged;
        host.Connection.StateChanged += OnLinkChanged;
        Closed += (_, _) =>
        {
            host.Connection.DisplayGroupsChanged -= OnGroupsChanged;
            host.Connection.StateChanged -= OnLinkChanged;
        };
        RefreshGroups();
        RefreshStatus();
    }

    private void OnGroupsChanged() => Dispatcher.BeginInvoke(RefreshGroups);

    private void OnLinkChanged(TickerLauncher.Ib.LinkState _) => Dispatcher.BeginInvoke(RefreshStatus);

    private void RefreshStatus()
    {
        var (text, color) = _host.Connection.State switch
        {
            TickerLauncher.Ib.LinkState.Connected => ("TWS подключена", "Ok"),
            TickerLauncher.Ib.LinkState.Connecting => ("Подключение…", "Accent"),
            _ => ("Нет соединения", "Danger")
        };
        StatusText.Text = text;
        if (TryFindResource(color) is System.Windows.Media.Brush brush)
            StatusDot.Fill = brush;
    }

    private void RefreshGroups()
    {
        var selected = _group;
        GroupPicker.ItemsSource = Enumerable.Range(1, 7).Select(group => Chip(group, group == selected)).ToList();
        var rows = _host.Connection.DisplayGroups.Select(row => LiveRow(row, selected)).ToList();
        GroupList.ItemsSource = rows;
        GroupsEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static GroupChip Chip(int group, bool selected) => new(
        group,
        selected,
        selected ? Visibility.Visible : Visibility.Collapsed,
        Brush(UiPalette.GroupFill(group)),
        Brush(UiPalette.GroupText(group)));

    private GroupRow LiveRow(DisplayGroupRow row, int selected)
    {
        var empty = string.IsNullOrWhiteSpace(row.ContractInfo)
            || row.ContractInfo.Equals("none", StringComparison.OrdinalIgnoreCase);
        var symbol = empty ? "—" : string.IsNullOrWhiteSpace(row.Symbol) ? row.ContractInfo : row.Symbol;
        var detail = empty ? "" : row.ContractInfo;
        var background = row.GroupId == selected ? BrushOf("RowSelected") : BrushOf("Row");
        return new GroupRow(row.GroupId, symbol, detail, Brush(UiPalette.GroupFill(row.GroupId)), Brush(UiPalette.GroupText(row.GroupId)), background);
    }

    private static System.Windows.Media.SolidColorBrush Brush(string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        var brush = new System.Windows.Media.SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private System.Windows.Media.Brush BrushOf(string key) => TryFindResource(key) as System.Windows.Media.Brush ?? System.Windows.Media.Brushes.Transparent;

    private void OnPickGroup(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button button && int.TryParse(button.Tag?.ToString(), out var group))
        {
            _group = group;
            RefreshGroups();
        }
    }

    public void LoadFrom(AppSettings settings)
    {
        _group = settings.DisplayGroup;
        HotkeyBox.Text = settings.Hotkey;
        HostBox.Text = settings.Host;
        PortBox.Text = settings.Port.ToString();
        ClientIdBox.Text = settings.ClientId.ToString();
        HistoryBox.Text = settings.HistorySize.ToString();
        ThemeBox.SelectedIndex = string.Equals(settings.Theme, "light", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        AutostartBox.IsChecked = settings.Autostart;
        UpdateUrlBox.Text = settings.UpdateUrl;
        UpdateTokenBox.Password = "";
        VersionLine.Text = "Версия " + AppVersion.Display;
        RefreshTokenHint();
        Message.Text = "";
        RefreshGroups();
        RefreshStatus();
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!TryRead(out var settings, out var problem))
        {
            Message.Text = problem;
            Message.Foreground = BrushOf("Danger");
            return;
        }

        var typed = UpdateTokenBox.Password;
        if (!string.IsNullOrWhiteSpace(typed) && UpdateFeed.NormalizeToken(typed) == null)
        {
            Message.Foreground = BrushOf("Danger");
            Message.Text = "Токен не похож на ключ GitHub.";
            return;
        }

        var result = _host.Apply(settings, string.IsNullOrWhiteSpace(typed) ? null : typed);
        if (!result.Saved)
        {
            // Nothing was applied. Keep the typed token so the user does not lose it.
            Message.Foreground = BrushOf("Danger");
            Message.Text = result.Warning;
            return;
        }

        UpdateTokenBox.Password = "";
        RefreshTokenHint();
        RefreshGroups();
        Message.Foreground = string.IsNullOrEmpty(result.Warning) ? BrushOf("Text") : BrushOf("Danger");
        Message.Text = string.IsNullOrEmpty(result.Warning)
            ? "Сохранено. Горячая клавиша и порт применяются сразу."
            : "Сохранено, но не всё применилось: " + result.Warning;
    }

    private async void OnSelfTest(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        Message.Foreground = BrushOf("Text");
        Message.Text = "Проверяю TWS… заявки не отправляются, группа окон не меняется.";
        try
        {
            var report = await _host.Connection.SelfTestAsync();
            Message.Text = Format(report);
        }
        catch (Exception ex)
        {
            _host.Log.Error("self-test failed: " + ex.Message);
            Message.Foreground = BrushOf("Danger");
            Message.Text = "Проверка не выполнена: " + ex.Message;
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void OnCheckUpdates(object sender, RoutedEventArgs e) => _host.RequestUpdateCheck();

    private async void OnProbeFeed(object sender, RoutedEventArgs e)
    {
        ProbeButton.IsEnabled = false;
        Message.Foreground = BrushOf("Text");
        Message.Text = "Проверяю доступ к релизам…";
        try
        {
            var typed = UpdateTokenBox.Password;
            var token = string.IsNullOrWhiteSpace(typed)
                ? TokenVault.Unprotect(_host.Settings.UpdateTokenProtected)
                : typed;
            var url = UpdateFeed.Resolve(UpdateUrlBox.Text, null);
            var access = await GitHubFeed.ProbeAsync(url, token);
            Message.Foreground = access is FeedAccess.Ready or FeedAccess.NoReleases ? BrushOf("Ok") : BrushOf("Danger");
            Message.Text = GitHubFeed.Describe(access);
        }
        catch (Exception ex)
        {
            _host.Log.Error("feed probe: " + UpdateFeed.Redact(ex.Message, UpdateTokenBox.Password));
            Message.Foreground = BrushOf("Danger");
            Message.Text = GitHubFeed.Describe(FeedAccess.Unreachable);
        }
        finally
        {
            ProbeButton.IsEnabled = true;
        }
    }

    private void OnClearToken(object sender, RoutedEventArgs e)
    {
        UpdateTokenBox.Password = "";
        var copy = _host.Settings.Clone();
        var result = _host.Apply(copy, "");
        RefreshTokenHint();
        if (!result.Saved)
        {
            Message.Foreground = BrushOf("Danger");
            Message.Text = "Токен не удалён. " + result.Warning;
            return;
        }

        Message.Foreground = BrushOf("Text");
        Message.Text = "Токен удалён. Проверки обновлений остановлены.";
    }

    private void RefreshTokenHint()
    {
        TokenHint.Text = string.IsNullOrEmpty(_host.Settings.UpdateTokenProtected)
            ? "Без токена обновления не проверяются. Токен хранится зашифрованным для текущего пользователя Windows и в журнал не пишется."
            : "Токен сохранён. Поле выше его не показывает. Новый ключ заменит сохранённый после «Сохранить».";
    }

    private void OnCaptureHotkey(object sender, RoutedEventArgs e)
    {
        _captureHotkey = true;
        Message.Foreground = BrushOf("Text");
        Message.Text = "Нажмите сочетание с Ctrl, Alt, Shift или Win. Esc — отмена.";
        HotkeyBox.Focus();
    }

    private void OnHotkeyPreview(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (!_captureHotkey)
            return;

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            _captureHotkey = false;
            return;
        }

        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin)
            return;

        var token = key switch
        {
            Key.Space => "Space",
            >= Key.A and <= Key.Z => key.ToString(),
            >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
            >= Key.NumPad0 and <= Key.NumPad9 => ((int)(key - Key.NumPad0)).ToString(),
            >= Key.F1 and <= Key.F12 => key.ToString(),
            _ => ""
        };
        if (token.Length == 0)
            return;

        var parts = new List<string>();
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(token);
        var text = string.Join('+', parts);
        if (!HotkeyParser.TryParse(text, out var chord, out _))
        {
            Message.Foreground = BrushOf("Danger");
            Message.Text = "Нужен хотя бы один модификатор: Ctrl, Alt, Shift или Win.";
            return;
        }

        HotkeyBox.Text = HotkeyParser.Format(chord);
        _captureHotkey = false;
    }

    private bool TryRead(out AppSettings settings, out string problem)
    {
        settings = _host.Settings.Clone();
        problem = "";
        settings.DisplayGroup = _group;
        settings.Hotkey = HotkeyBox.Text.Trim();
        settings.Host = HostBox.Text.Trim();
        if (!int.TryParse(PortBox.Text.Trim(), out var port))
        {
            problem = "Порт должен быть числом. Для paper обычно 7497, для live — 7496.";
            return false;
        }

        settings.Port = port;
        if (!int.TryParse(ClientIdBox.Text.Trim(), out var clientId))
        {
            problem = "clientId должен быть числом, по умолчанию 77.";
            return false;
        }

        settings.ClientId = clientId;
        if (!int.TryParse(HistoryBox.Text.Trim(), out var history))
        {
            problem = "Размер истории — число от 1 до 200.";
            return false;
        }

        settings.HistorySize = history;
        settings.Theme = ThemeBox.SelectedIndex == 1 ? "light" : "dark";
        settings.Autostart = AutostartBox.IsChecked == true;
        settings.UpdateUrl = UpdateUrlBox.Text.Trim();

        var problems = SettingsValidator.Problems(settings);
        if (problems.Count > 0)
        {
            problem = problems[0] switch
            {
                "group" => "Группа должна быть от 1 до 7.",
                "host" => "Укажите адрес, обычно 127.0.0.1.",
                "port" => "Порт должен быть от 1 до 65535.",
                "clientId" => "clientId должен быть от 0 до 999999.",
                "history" => "Размер истории — от 1 до 200.",
                "hotkey" => "Горячая клавиша задаётся как Ctrl+Space.",
                "updateUrl" => "Канал обновлений — адрес https:// без логина и пароля в ссылке.",
                "updateToken" => "Токен слишком длинный.",
                _ => "Проверьте поля настроек."
            };
            return false;
        }

        settings = SettingsValidator.Normalize(settings);
        return true;
    }

    private static string Format(SelfTestReport report)
    {
        if (!report.Connected)
            return "Соединения нет. " + report.Detail + "\nЗаявки не отправлялись.";

        if (!report.AaplIsUsStock)
            return "Соединение есть, но AAPL не подтверждён как акция STK/USD. " + report.Detail + "\nГруппа окон не менялась. Заявки не отправлялись.";

        var groups = report.DisplayGroups.Count == 0
            ? "TWS не вернул группы"
            : string.Join(", ", report.DisplayGroups);
        return "Соединение есть.\n"
            + $"AAPL — акция STK/USD, conId {report.AaplConId}, площадка {report.AaplPrimary}.\n"
            + $"Группы окон: {groups}.\n"
            + "Группа не переключалась. Заявки не отправлялись.";
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.TextBox and not System.Windows.Controls.PasswordBox)
            DragMove();
    }

    private sealed record GroupChip(int GroupId, bool Selected, Visibility Mark, System.Windows.Media.Brush Chip, System.Windows.Media.Brush ChipText);

    private sealed record GroupRow(int GroupId, string Symbol, string Detail, System.Windows.Media.Brush Chip, System.Windows.Media.Brush ChipText, System.Windows.Media.Brush RowBackground);
}
