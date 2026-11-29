using System.Windows;
using System.Windows.Input;
using TickerLauncher.App.Updates;
using TickerLauncher.Core.Settings;
using TickerLauncher.Core.Updates;
using Wpf.Ui.Controls;
using Control = System.Windows.Controls.Control;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using TextBlock = System.Windows.Controls.TextBlock;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

/// <summary>
/// «Обновления»: the version with the update state, the GitHub token and, under «Дополнительно»,
/// the update channel. The token is saved only by its own button, stored DPAPI-protected and
/// never shown or logged. The channel applies when focus moves to another control of the window,
/// on Enter, or when the window closes.
/// </summary>
internal partial class UpdatesPage : UserControl, ISettingsPage
{
    private const string BadToken = "Токен не похож на ключ GitHub.";
    private const string NoTokenHint = "Без токена обновления не проверяются. Токен хранится зашифрованным для текущего пользователя Windows и в журнал не пишется.";
    private const string SavedTokenHint = "Токен сохранён. Поле его не показывает. Новый ключ заменит сохранённый после «Сохранить токен».";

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
        ShowToken();
        ShowChannel();
    }

    /// <summary>Applies a channel still being typed. A typed token is not saved: it has its own button.</summary>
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

    private void OnSaveToken(object sender, RoutedEventArgs e)
    {
        var typed = TokenBox.Password;
        if (UpdateFeed.NormalizeToken(typed) == null)
        {
            ShowError(TokenError, BadToken, TokenBox);
            return;
        }

        var result = _host.Update(_ => { }, typed);
        _owner.Report(result);
        // Nothing was applied. Keep the typed token so the user does not lose it.
        if (!result.Saved)
            return;

        TokenBox.Clear();
        ShowToken();
    }

    private async void OnProbeFeed(object sender, RoutedEventArgs e)
    {
        ProbeButton.IsEnabled = false;
        ShowProbe(InfoBarSeverity.Informational, "Проверяю доступ к релизам…");
        var typed = TokenBox.Password;
        var token = string.IsNullOrWhiteSpace(typed)
            ? TokenVault.Unprotect(_host.Settings.UpdateTokenProtected)
            : typed;
        try
        {
            var url = UpdateFeed.Resolve(_host.Settings.UpdateUrl, null);
            var access = await GitHubFeed.ProbeAsync(url, token);
            var severity = access is FeedAccess.Ready or FeedAccess.NoReleases ? InfoBarSeverity.Success : InfoBarSeverity.Error;
            ShowProbe(severity, GitHubFeed.Describe(access));
        }
        catch (Exception ex)
        {
            // The probe sends the trimmed token, so redacting the trimmed one covers both spellings.
            _host.Log.Error("feed probe: " + UpdateFeed.Redact(ex.Message, token?.Trim()));
            ShowProbe(InfoBarSeverity.Error, GitHubFeed.Describe(FeedAccess.Unreachable));
        }
        finally
        {
            ProbeButton.IsEnabled = true;
        }
    }

    private void ShowProbe(InfoBarSeverity severity, string message)
    {
        ProbeResult.Severity = severity;
        ProbeResult.Message = message;
        ProbeResult.IsOpen = true;
    }

    private void OnDeleteToken(object sender, RoutedEventArgs e)
    {
        TokenBox.Clear();
        _owner.Report(_host.Update(_ => { }, ""));
        ShowToken();
    }

    /// <summary>Shows whether a token is saved. An earlier access check was about the old token, so it closes.</summary>
    private void ShowToken()
    {
        var saved = !string.IsNullOrEmpty(_host.Settings.UpdateTokenProtected);
        TokenHint.Text = saved ? SavedTokenHint : NoTokenHint;
        DeleteTokenButton.IsEnabled = saved;
        ProbeResult.IsOpen = false;
        ShowError(TokenError, "", TokenBox);
    }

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
