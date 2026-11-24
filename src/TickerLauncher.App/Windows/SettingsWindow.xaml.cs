using System.Windows;
using System.Windows.Input;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Text;
using TickerLauncher.Ib;

namespace TickerLauncher.App.Windows;

public partial class SettingsWindow : Window
{
    private readonly AppHost _host;
    private bool _captureHotkey;

    public SettingsWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        for (var group = 1; group <= 7; group++)
            GroupBox.Items.Add(group);
        ThemeBox.Items.Add("Тёмная");
        ThemeBox.Items.Add("Светлая");
        HotkeyBox.PreviewKeyDown += OnHotkeyPreview;
        LoadFrom(host.Settings);
        host.Connection.DisplayGroupsChanged += OnGroupsChanged;
        Closed += (_, _) => host.Connection.DisplayGroupsChanged -= OnGroupsChanged;
        RefreshGroups();
    }

    private void OnGroupsChanged() => Dispatcher.BeginInvoke(RefreshGroups);

    private void RefreshGroups()
    {
        GroupList.ItemsSource = _host.Connection.DisplayGroups
            .Select(row => new GroupLine(row.GroupId, FormatGroup(row)))
            .ToList();
    }

    private static string FormatGroup(DisplayGroupRow row)
    {
        if (string.IsNullOrWhiteSpace(row.ContractInfo))
            return row.GroupId + ": пусто";
        if (string.IsNullOrWhiteSpace(row.Symbol))
            return row.GroupId + ": " + row.ContractInfo;
        return row.GroupId + ": " + row.Symbol + " (" + row.ContractInfo + ")";
    }

    private void OnPickGroup(object sender, RoutedEventArgs e)
    {
        if (sender is System.Windows.Controls.Button button && int.TryParse(button.Tag?.ToString(), out var group))
            GroupBox.SelectedItem = group;
    }

    private sealed record GroupLine(int GroupId, string Label);

    public void LoadFrom(AppSettings settings)
    {
        GroupBox.SelectedItem = settings.DisplayGroup;
        HotkeyBox.Text = settings.Hotkey;
        HostBox.Text = settings.Host;
        PortBox.Text = settings.Port.ToString();
        ClientIdBox.Text = settings.ClientId.ToString();
        HistoryBox.Text = settings.HistorySize.ToString();
        ThemeBox.SelectedIndex = string.Equals(settings.Theme, "light", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
        AutostartBox.IsChecked = settings.Autostart;
        Message.Text = "Порт 7497 — paper, 7496 — live. Заявки это окно не отправляет.";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (!TryRead(out var settings, out var problem))
        {
            Message.Text = problem;
            return;
        }

        var hotkeyError = _host.Apply(settings);
        Message.Text = string.IsNullOrEmpty(hotkeyError)
            ? "Сохранено. Горячая клавиша и порт применяются сразу."
            : "Сохранено, но горячая клавиша не включилась: " + hotkeyError;
    }

    private async void OnSelfTest(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        Message.Text = "Проверяю paper/live TWS… заявки не отправляются, группа окон не меняется.";
        try
        {
            var report = await _host.Connection.SelfTestAsync();
            Message.Text = Format(report);
        }
        catch (Exception ex)
        {
            _host.Log.Error("self-test failed: " + ex.Message);
            Message.Text = "Проверка не выполнена: " + ex.Message;
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void OnCaptureHotkey(object sender, RoutedEventArgs e)
    {
        _captureHotkey = true;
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
        if (GroupBox.SelectedItem is int group)
            settings.DisplayGroup = group;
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
        if (e.ButtonState == MouseButtonState.Pressed && e.OriginalSource is not System.Windows.Controls.TextBox)
            DragMove();
    }
}
