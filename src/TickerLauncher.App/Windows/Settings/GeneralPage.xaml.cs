using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TickerLauncher.Core.Hotkey;
using TickerLauncher.Core.Settings;
using TickerLauncher.Ib;
using Wpf.Ui.Controls;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using KeyEventHandler = System.Windows.Input.KeyEventHandler;
using RadioButton = System.Windows.Controls.RadioButton;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

/// <summary>
/// «Основное»: default group, hotkey, theme, autostart and history size. Each control saves
/// its value at once through AppHost and reports the result to the window.
/// </summary>
internal partial class GeneralPage : UserControl, ISettingsPage
{
    private const string HotkeyHintText = "Открывает строку ввода. Ctrl+Space часто занят переключением языка. Попробуйте Ctrl+Alt+Space.";
    private const string RecordingHintText = "Нажмите сочетание с Ctrl, Alt, Shift или Win. Esc — отмена.";

    private readonly AppHost _host;
    private readonly SettingsWindow _owner;
    private bool _showing;
    private bool _recording;

    public GeneralPage(AppHost host, SettingsWindow owner)
    {
        _host = host;
        _owner = owner;
        InitializeComponent();
        // Handled keys too: the navigation frame marks F5 handled before it reaches the row.
        HotkeyCard.AddHandler(PreviewKeyDownEvent, new KeyEventHandler(OnHotkeyPreview), handledEventsToo: true);
        HotkeyCard.IsKeyboardFocusWithinChanged += (_, e) =>
        {
            if (!(bool)e.NewValue)
                StopRecording();
        };
        host.Connection.DisplayGroupsChanged += OnGroupsChanged;
        owner.Closed += (_, _) => host.Connection.DisplayGroupsChanged -= OnGroupsChanged;

        ShowGroup();
        ShowHotkey();
        ShowRecording();
        ShowTheme();
        ShowAutostart();
        ShowHistory();
    }

    /// <summary>Test seam: the modifier keys held while a chord is recorded.</summary>
    internal Func<ModifierKeys> Modifiers { get; set; } = () => Keyboard.Modifiers;

    /// <summary>A history size typed but not yet confirmed with Enter or Tab is applied when the window closes.</summary>
    public void CommitPendingEdits()
    {
        if (SettingsFields.TryHistorySize(HistoryBox.Text, out var size, out _) && size != _host.Settings.HistorySize)
            Apply(s => s.HistorySize = size);
    }

    private void Apply(Action<AppSettings> change) => _owner.Report(_host.Update(change));

    private void OnPickGroup(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: { } tag } && int.TryParse(tag.ToString(), out var group))
            Apply(s => s.DisplayGroup = group);
        ShowGroup();
    }

    private void OnGroupsChanged() => Dispatcher.BeginInvoke(ShowGroup);

    private void ShowGroup()
    {
        var selected = _host.Settings.DisplayGroup;
        foreach (var dot in GroupDots.Children.OfType<RadioButton>())
            dot.IsChecked = (string)dot.Tag == selected.ToString(CultureInfo.InvariantCulture);
        var rows = _host.Connection.DisplayGroups.Select(row => LiveRow(row, selected)).ToList();
        GroupList.ItemsSource = rows;
        GroupsEmpty.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private GroupRow LiveRow(DisplayGroupRow row, int selected)
    {
        var empty = string.IsNullOrWhiteSpace(row.ContractInfo)
            || row.ContractInfo.Equals("none", StringComparison.OrdinalIgnoreCase);
        var symbol = empty ? "—" : string.IsNullOrWhiteSpace(row.Symbol) ? row.ContractInfo : row.Symbol;
        var detail = empty ? "" : row.ContractInfo;
        // Brushes Group1..Group7 come from UiPalette; any other number is grey like UiPalette.GroupFill.
        var key = "Group" + (row.GroupId is >= 1 and <= 7 ? row.GroupId : 7);
        return new GroupRow(row.GroupId, symbol, detail, BrushOf(key), BrushOf(key + "Text"), row.GroupId == selected);
    }

    private Brush BrushOf(string key) => TryFindResource(key) as Brush ?? Brushes.Transparent;

    private void OnChangeHotkey(object sender, RoutedEventArgs e)
    {
        _recording = true;
        ShowHotkeyError("");
        ShowRecording();
        ChangeHotkey.Focus();
    }

    private void StopRecording()
    {
        if (!_recording)
            return;
        _recording = false;
        ShowHotkeyError("");
        ShowRecording();
    }

    private void OnHotkeyPreview(object sender, KeyEventArgs e)
    {
        if (!_recording)
            return;

        e.Handled = true;
        if (e.Key == Key.Escape)
        {
            StopRecording();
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

        var modifiers = Modifiers();
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(token);
        var text = string.Join('+', parts);
        if (!HotkeyParser.TryParse(text, out var chord, out _))
        {
            ShowHotkeyError("Нужен хотя бы один модификатор: Ctrl, Alt, Shift или Win.");
            return;
        }

        StopRecording();
        var result = _host.ChangeHotkey(chord);
        if (result.Saved)
            _owner.Report(result);
        else
            ShowHotkeyError(result.Warning); // nothing was saved and the previous chord still works
        ShowHotkey();
    }

    private void ShowHotkey()
    {
        var hotkey = _host.Settings.Hotkey;
        HotkeyKeys.ItemsSource = hotkey.Split('+');
        AutomationProperties.SetName(HotkeyKeys, hotkey);
    }

    private void ShowRecording()
    {
        HotkeyKeys.Visibility = _recording ? Visibility.Collapsed : Visibility.Visible;
        Recording.Visibility = _recording ? Visibility.Visible : Visibility.Collapsed;
        HotkeyHint.Text = _recording ? RecordingHintText : HotkeyHintText;
    }

    private void ShowHotkeyError(string error)
    {
        HotkeyError.Text = error;
        HotkeyError.Visibility = error.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_showing || ThemeBox.SelectedItem is not ComboBoxItem { Tag: string theme })
            return;
        Apply(s => s.Theme = theme);
        ShowTheme();
    }

    private void ShowTheme() => Showing(() =>
        ThemeBox.SelectedItem = ThemeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(item => (string)item.Tag == _host.Settings.Theme));

    private void OnAutostartClick(object sender, RoutedEventArgs e)
    {
        var on = AutostartSwitch.IsChecked == true;
        Apply(s => s.Autostart = on);
        ShowAutostart();
    }

    private void ShowAutostart() => AutostartSwitch.IsChecked = _host.Settings.Autostart;

    private void OnHistoryChanged(object sender, NumberBoxValueChangedEventArgs e)
    {
        if (_showing)
            return;

        var text = HistoryBox.Value is double value ? value.ToString(CultureInfo.CurrentCulture) : "";
        if (!SettingsFields.TryHistorySize(text, out var size, out var error))
        {
            // The wrong value stays in the box, marked, and never reaches the file.
            HistoryError.Text = error;
            HistoryError.Visibility = Visibility.Visible;
            HistoryBox.SetResourceReference(BorderBrushProperty, "AppDanger");
            return;
        }

        if (size != _host.Settings.HistorySize)
            Apply(s => s.HistorySize = size);
        ShowHistory();
    }

    private void ShowHistory()
    {
        HistoryError.Visibility = Visibility.Collapsed;
        HistoryBox.ClearValue(BorderBrushProperty);
        Showing(() => HistoryBox.Value = _host.Settings.HistorySize);
    }

    /// <summary>Puts a saved value into a control without treating it as the person's change.</summary>
    private void Showing(Action show)
    {
        _showing = true;
        try
        {
            show();
        }
        finally
        {
            _showing = false;
        }
    }

    private sealed record GroupRow(int GroupId, string Symbol, string Detail, Brush Chip, Brush ChipText, bool Selected);
}
