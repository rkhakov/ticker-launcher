using System.Globalization;
using System.Windows;
using System.Windows.Input;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Text;
using TickerLauncher.Ib;
using Wpf.Ui.Controls;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using LinkState = TickerLauncher.Ib.LinkState;
using TextBlock = System.Windows.Controls.TextBlock;
using TextBox = Wpf.Ui.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

/// <summary>
/// «Подключение»: the link to TWS with a self-test, the account (port) and, under «Дополнительно»,
/// the address and clientId. A choice applies at once; a typed field applies when focus moves to
/// another control of the window, on Enter, or when the window closes, so TWS is not reconnected
/// on every keystroke or when the person switches to another window halfway through a number.
/// </summary>
internal partial class ConnectionPage : UserControl, ISettingsPage
{
    private const int PaperPort = 7497;
    private const int LivePort = 7496;

    private readonly AppHost _host;
    private readonly SettingsWindow _owner;
    private bool _showing;

    public ConnectionPage(AppHost host, SettingsWindow owner)
    {
        _host = host;
        _owner = owner;
        InitializeComponent();
        host.Connection.StateChanged += OnLinkChanged;
        owner.Closed += (_, _) => host.Connection.StateChanged -= OnLinkChanged;

        ShowStatus();
        ShowPort();
        ShowHost();
        ShowClientId();
    }

    /// <summary>Applies a port, address or clientId still being typed (focus never left the field).</summary>
    public void CommitPendingEdits()
    {
        CommitPort();
        CommitHost();
        CommitClientId();
    }

    private void Apply(Action<AppSettings> change) => _owner.Report(_host.Update(change));

    private void OnLinkChanged(LinkState _) => Dispatcher.BeginInvoke(ShowStatus);

    private void ShowStatus()
    {
        var connection = _host.Connection;
        var state = connection.State;
        var settings = _host.Settings;
        StatusTitle.Text = ConnectionText.Footer(state == LinkState.Connected, state == LinkState.Connecting, settings.Port);
        StatusHint.Text = $"Адрес {settings.Host}, порт {settings.Port.ToString(CultureInfo.InvariantCulture)}";
        StatusIcon.Symbol = state == LinkState.Connected ? SymbolRegular.PlugConnected24 : SymbolRegular.PlugDisconnected24;
        StatusIcon.SetResourceReference(IconElement.ForegroundProperty, state switch
        {
            LinkState.Connected => "AppSuccess",
            LinkState.Connecting => "AppWarning",
            _ => "AppDanger"
        });
        var error = state == LinkState.Connected || connection.LastConnectError == LaunchError.None
            ? ""
            : UserText.For(connection.LastConnectError, connection.LastConnectDetail);
        ShowError(StatusError, error);
    }

    private async void OnSelfTest(object sender, RoutedEventArgs e)
    {
        TestButton.IsEnabled = false;
        ShowTestResult(InfoBarSeverity.Informational, "Проверяю TWS… заявки не отправляются, группа окон не меняется.");
        try
        {
            var report = await _host.Connection.SelfTestAsync();
            var severity = !report.Connected ? InfoBarSeverity.Error
                : !report.AaplIsUsStock ? InfoBarSeverity.Warning
                : InfoBarSeverity.Success;
            ShowTestResult(severity, Format(report));
        }
        catch (Exception ex)
        {
            _host.Log.Error("self-test failed: " + ex.Message);
            ShowTestResult(InfoBarSeverity.Error, "Проверка не выполнена: " + ex.Message);
        }
        finally
        {
            TestButton.IsEnabled = true;
        }
    }

    private void ShowTestResult(InfoBarSeverity severity, string message)
    {
        TestResult.Severity = severity;
        TestResult.Message = message;
        TestResult.IsOpen = true;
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

    private void OnReconnect(object sender, RoutedEventArgs e) => _host.Connection.ReconnectNow();

    private void OnPickPort(object sender, RoutedEventArgs e)
    {
        if (_showing || sender is not FrameworkElement { Tag: string tag } || !int.TryParse(tag, out var port))
            return;
        if (port != _host.Settings.Port)
            Apply(s => s.Port = port);
        ShowPort();
    }

    /// <summary>Opens the port field; nothing is saved until the number is confirmed.</summary>
    private void OnPickOtherPort(object sender, RoutedEventArgs e)
    {
        if (_showing)
            return;
        PortBox.IsEnabled = true;
        PortBox.Focus();
        PortBox.SelectAll();
    }

    private void OnFieldKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            Commit(sender);
    }

    private void OnFieldLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (FieldFocus.MovedWithinWindow((DependencyObject)sender, e))
            Commit(sender);
    }

    private void Commit(object field)
    {
        if (ReferenceEquals(field, PortBox))
            CommitPort();
        else if (ReferenceEquals(field, HostBox))
            CommitHost();
        else if (ReferenceEquals(field, ClientIdBox))
            CommitClientId();
    }

    private void CommitPort()
    {
        if (!SettingsFields.TryPort(PortBox.Text, out var port, out var error))
        {
            ShowError(PortError, error, PortBox);
            return;
        }

        if (port != _host.Settings.Port)
            Apply(s => s.Port = port);
        ShowPort();
    }

    private void CommitHost()
    {
        if (!SettingsFields.TryHost(HostBox.Text, out var address, out var error))
        {
            ShowError(HostError, error, HostBox);
            return;
        }

        if (!string.Equals(address, _host.Settings.Host, StringComparison.Ordinal))
            Apply(s => s.Host = address);
        ShowHost();
    }

    private void CommitClientId()
    {
        if (!SettingsFields.TryClientId(ClientIdBox.Text, out var clientId, out var error))
        {
            ShowError(ClientIdError, error, ClientIdBox);
            return;
        }

        if (clientId != _host.Settings.ClientId)
            Apply(s => s.ClientId = clientId);
        ShowClientId();
    }

    /// <summary>Shows the saved port: the matching choice, the number in the field and the live warning.</summary>
    private void ShowPort()
    {
        var port = _host.Settings.Port;
        _showing = true;
        try
        {
            PaperChoice.IsChecked = port == PaperPort;
            LiveChoice.IsChecked = port == LivePort;
            OtherChoice.IsChecked = port is not (PaperPort or LivePort);
        }
        finally
        {
            _showing = false;
        }

        PortBox.IsEnabled = OtherChoice.IsChecked == true;
        PortBox.Text = port.ToString(CultureInfo.InvariantCulture);
        LiveWarning.IsOpen = port == LivePort;
        ShowError(PortError, "", PortBox);
        // The address line of the status card names the port too.
        ShowStatus();
    }

    private void ShowHost()
    {
        HostBox.Text = _host.Settings.Host;
        ShowError(HostError, "", HostBox);
        ShowStatus();
    }

    private void ShowClientId()
    {
        ClientIdBox.Text = _host.Settings.ClientId.ToString(CultureInfo.InvariantCulture);
        ShowError(ClientIdError, "", ClientIdBox);
    }

    /// <summary>A wrong value stays in its field, marked, with the reason under it; it never reaches the file.</summary>
    private static void ShowError(TextBlock line, string error, TextBox? field = null)
    {
        line.Text = error;
        line.Visibility = error.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (field == null)
            return;
        if (error.Length == 0)
            field.ClearValue(BorderBrushProperty);
        else
            field.SetResourceReference(BorderBrushProperty, "AppDanger");
    }
}
