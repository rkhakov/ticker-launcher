using System.Windows;
using System.Windows.Input;
using TickerLauncher.Core.Settings;
using Control = System.Windows.Controls.Control;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBlock = System.Windows.Controls.TextBlock;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

/// <summary>
/// «Обновления»: the version with the update state and, under «Дополнительно»,
/// the update channel. The channel applies when focus moves to another control of the window,
/// on Enter, or when the window closes.
/// </summary>
internal partial class UpdatesPage : UserControl, ISettingsPage
{
    private readonly AppHost _host;
    private readonly SettingsWindow _owner;

    public UpdatesPage(AppHost host, SettingsWindow owner)
    {
        _host = host;
        _owner = owner;
        InitializeComponent();
        VersionTitle.Text = "Версия " + AppVersion.Display;
        host.UpdateStateChanged += ShowState;
        owner.Closed += (_, _) => host.UpdateStateChanged -= ShowState;

        ShowState();
        ShowChannel();
    }

    /// <summary>Applies a channel still being typed.</summary>
    public void CommitPendingEdits() => CommitChannel();

    private void ShowState()
    {
        var checking = _host.IsCheckingForUpdates;
        StateText.Text = _host.UpdateState;
        // A hidden ring that is still indeterminate would keep WPF ticking.
        CheckRing.IsIndeterminate = checking;
        CheckRing.Visibility = checking ? Visibility.Visible : Visibility.Collapsed;
        UpToDateIcon.Visibility = _host.IsUpToDate ? Visibility.Visible : Visibility.Collapsed;
        CheckButton.IsEnabled = !checking;
        RestartButton.Visibility = _host.DownloadedUpdate == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnCheckUpdates(object sender, RoutedEventArgs e) => _host.RequestUpdateCheck();

    private void OnRestart(object sender, RoutedEventArgs e) => _host.RequestRestartForUpdate();

    private void OnChannelKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
            CommitChannel();
    }

    private void OnChannelLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (FieldFocus.MovedWithinWindow((DependencyObject)sender, e))
            CommitChannel();
    }

    private void CommitChannel()
    {
        if (!SettingsFields.TryUpdateUrl(ChannelBox.Text, out var url, out var error))
        {
            ShowError(ChannelError, error, ChannelBox);
            return;
        }

        if (!string.Equals(url, _host.Settings.UpdateUrl, StringComparison.Ordinal))
            _owner.Report(_host.Update(s => s.UpdateUrl = url));
        ShowChannel();
    }

    private void ShowChannel()
    {
        ChannelBox.Text = _host.Settings.UpdateUrl;
        ShowError(ChannelError, "", ChannelBox);
    }

    /// <summary>A wrong value stays in its field, marked, with the reason under it; it never reaches the file.</summary>
    private static void ShowError(TextBlock line, string error, Control field)
    {
        line.Text = error;
        line.Visibility = error.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (error.Length == 0)
            field.ClearValue(BorderBrushProperty);
        else
            field.SetResourceReference(BorderBrushProperty, "AppDanger");
    }
}
