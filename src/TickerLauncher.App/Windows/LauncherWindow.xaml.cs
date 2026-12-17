using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using TickerLauncher.App.Native;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Text;
using TickerLauncher.Core.Ticker;
using TickerLauncher.Ib;

namespace TickerLauncher.App.Windows;

public partial class LauncherWindow : Window
{
    private readonly AppHost _host;
    private SuggestionSession _session;
    private IntPtr _previous;
    private bool _suppress;
    private bool _busy;
    private DateTime _openedUtc;
    private bool _acceptDeactivate;
    private bool _closing;
    private int _closeVersion;
    private int _shown;
    private CancellationTokenSource? _launch;

    public LauncherWindow(AppHost host)
    {
        _host = host;
        _session = new SuggestionSession(host.History, host.Settings.DisplayGroup);
        InitializeComponent();
        Shell.RenderTransform = new TranslateTransform(0, 12);
        UpdateStatus();
        _host.Connection.StateChanged += _ => Dispatcher.BeginInvoke(UpdateStatus);
    }

    public void Open(IntPtr previousForeground)
    {
        _host.Log.Info("popup show attempt previous=" + previousForeground);
        // Cancels a close that is still waiting for its transparent frame.
        _closeVersion++;
        _closing = false;
        // The hotkey pressed while the popup is in front reports the popup itself. Focus must
        // still go back to the window that was active before it.
        if (previousForeground != new WindowInteropHelper(this).Handle)
            _previous = previousForeground;
        _openedUtc = DateTime.UtcNow;
        _acceptDeactivate = false;
        // A launch still running belongs to the popup that was closed; this one takes Enter at once.
        _shown++;
        _busy = false;
        _session = new SuggestionSession(_host.History, _host.Settings.DisplayGroup);
        _suppress = true;
        Input.Text = "";
        _suppress = false;
        SetError("");
        _session.SetText("");
        RefreshSuggestions();
        UpdateStatus();
        Show();
        UpdateLayout();
        PositionOnActiveMonitor();
        Activate();
        // Activate raises no Activated for a window that is already active (the hotkey pressed twice),
        // so OnActivated would never re-enable closing on deactivate.
        if (IsActive)
            Dispatcher.BeginInvoke(() => _acceptDeactivate = true);
        Input.Focus();
        Keyboard.Focus(Input);
        AnimateIn();
        _host.Log.Info($"popup shown visible={IsVisible} left={Left:0} top={Top:0} width={ActualWidth:0} height={ActualHeight:0} active={IsActive}");
    }

    private void AnimateIn()
    {
        Shell.Opacity = 0;
        if (Shell.RenderTransform is not TranslateTransform shift)
        {
            shift = new TranslateTransform(0, 12);
            Shell.RenderTransform = shift;
        }

        shift.Y = 12;
        var fade = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(120))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        var slide = new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(140))
        {
            EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
        };
        Shell.BeginAnimation(OpacityProperty, fade);
        shift.BeginAnimation(TranslateTransform.YProperty, slide);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        NativeWin.HideFromAltTab(new WindowInteropHelper(this).Handle);
    }

    protected override void OnClosed(EventArgs e)
    {
        _closeVersion++; // a pending close has nothing left to hide
        base.OnClosed(e);
    }

    /// <summary>The window that gets focus back when the popup closes.</summary>
    internal IntPtr ReturnFocusTo => _previous;

    /// <summary>Gives focus back to a window. Tests record the calls instead.</summary>
    internal Action<IntPtr> RestoreFocus { get; set; } = NativeWin.RestoreForeground;

    /// <summary>How long a close waits for its transparent frame when WPF renders nothing.</summary>
    internal TimeSpan CloseFallback { get; set; } = TimeSpan.FromMilliseconds(200);

    private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (_closing)
        {
            // Closing: the popup is already transparent and focus is on its way back.
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            ClosePopup();
            return;
        }

        if (e.Key == Key.Down)
        {
            _session.Move(1);
            RefreshSuggestions();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Up)
        {
            _session.Move(-1);
            RefreshSuggestions();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Tab)
        {
            _suppress = true;
            Input.Text = _session.Complete();
            Input.CaretIndex = Input.Text.Length;
            _suppress = false;
            RefreshSuggestions();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            _ = SubmitAsync();
        }
    }

    private void OnTextChanged(object sender, TextChangedEventArgs e)
    {
        Placeholder.Visibility = string.IsNullOrEmpty(Input.Text) ? Visibility.Visible : Visibility.Collapsed;
        if (_suppress)
            return;
        _session.SetText(Input.Text);
        SetError("");
        RefreshSuggestions();
    }

    private void OnSuggestionClick(object sender, MouseButtonEventArgs e)
    {
        if (_closing)
            return;

        var element = e.OriginalSource as FrameworkElement;
        while (element != null && element.DataContext is not SuggestionRow)
            element = VisualTreeHelper.GetParent(element) as FrameworkElement;

        if (element?.DataContext is not SuggestionRow row)
            return;

        _suppress = true;
        Input.Text = row.Text;
        _suppress = false;
        _session.SetText(row.Text);
        _ = SubmitAsync();
    }

    private async Task SubmitAsync()
    {
        if (_busy)
            return;

        _busy = true;
        // A launch can outlive its popup: Esc or a click away closes it and the hotkey opens a new one.
        // Its result then belongs to nobody: it must not write into the popup open now or close it.
        var shown = _shown;
        // The ticker typed last is the one TWS shows: a new launch cancels one still on its way. Closing the
        // popup does not cancel, so Enter and then a click into TWS still opens the ticker.
        _launch?.Cancel();
        var launch = _launch = new CancellationTokenSource();
        var text = _session.TextForEnter();
        SetError("");
        StatusLine.Text = "Проверяю тикер…";
        try
        {
            var result = await _host.LaunchAsync(text, launch.Token);
            // Replaced by a newer launch: that one reports.
            if (launch.IsCancellationRequested)
                return;
            var confirmed = result.Ok && result.Confirmed;
            // The popup that started the launch is gone (Enter and then a click into TWS): a problem goes to
            // a balloon, or nobody sees it. A ticker TWS switched to needs no balloon; the open popup shows the result.
            if (shown != _shown || !IsVisible || _closing)
            {
                if (!confirmed)
                    _host.Notify(result.Message);
                return;
            }

            if (confirmed)
            {
                StatusLine.Text = result.Message;
                await Task.Delay(600);
                if (shown == _shown)
                    ClosePopup();
                return;
            }

            if (result.Ok)
                StatusLine.Text = result.Message;
            SetError(result.Ok ? "" : result.Message);
            UpdateStatus();
            Input.Focus();
        }
        catch (OperationCanceledException) when (launch.IsCancellationRequested)
        {
            // Replaced by a newer launch before it reached TWS: nothing was sent.
        }
        catch (Exception ex)
        {
            _host.Log.Error("launch failed: " + ex.Message);
            if (shown != _shown)
                return;
            SetError("Не удалось связаться с TWS");
            UpdateStatus();
        }
        finally
        {
            if (shown == _shown)
                _busy = false;
        }
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        Dispatcher.BeginInvoke(() => _acceptDeactivate = true);
    }

    private void OnDeactivated(object sender, EventArgs e)
    {
        if (!_acceptDeactivate || !IsVisible || _closing)
            return;
        if (DateTime.UtcNow - _openedUtc < TimeSpan.FromMilliseconds(200))
            return;
        _host.Log.Info("popup closed on deactivate");
        // The user clicked another window or switched to one: focus is already where they put it.
        // Sending it back to the window from before the popup would pull them out of that window,
        // or flash its taskbar button when Windows refuses.
        ClosePopup(restoreFocus: false);
    }

    // The window is layered (AllowsTransparency), and Show puts its last rendered frame back on screen
    // until WPF renders a new one. So the content goes transparent first and the window hides only
    // after that frame was rendered; otherwise the previous popup flashes for a frame on the next open.
    // Focus goes back at once: the hotkey pressed meanwhile then sees the right foreground window.
    private void ClosePopup(bool restoreFocus = true)
    {
        if (!IsVisible || _closing)
            return;

        _closing = true;
        var close = ++_closeVersion;
        Shell.BeginAnimation(OpacityProperty, null);
        Shell.Opacity = 0;
        if (restoreFocus)
            RestoreFocus(_previous);

        var frames = 0;
        var finished = false;
        // If WPF renders nothing (the desktop is locked, say), the popup still hides; the next open
        // may then flash the old frame once, as it did before this wait existed.
        var fallback = new DispatcherTimer { Interval = CloseFallback };
        void OnRendering(object? sender, EventArgs e)
        {
            // The first callback renders the transparent content, the second comes a frame later.
            if (++frames >= 2)
                Finish();
        }

        void Finish()
        {
            if (finished)
                return;
            finished = true;
            CompositionTarget.Rendering -= OnRendering;
            fallback.Stop();
            // Out of the render callback: hiding runs App's IsVisibleChanged handlers (update restart).
            Dispatcher.BeginInvoke(() =>
            {
                if (close != _closeVersion)
                    return;
                _closing = false;
                Hide();
            });
        }

        fallback.Tick += (_, _) => Finish();
        CompositionTarget.Rendering += OnRendering;
        fallback.Start();
    }

    private void RefreshSuggestions()
    {
        var rows = new List<SuggestionRow>();
        for (var index = 0; index < _session.Items.Count; index++)
        {
            var symbol = _session.Items[index];
            var specified = GroupSpecified(Input.Text);
            var group = _host.Settings.DisplayGroup;
            if (specified && TickerParser.TryParse(Input.Text, group, out var parsed, out _))
                group = parsed.DisplayGroup;
            var shown = TickerParser.WithGroupPrefix(group, specified, symbol);
            var entry = _host.History.Find(symbol);
            rows.Add(new SuggestionRow(shown, entry?.Name ?? "", entry?.Exchange ?? "", index == _session.SelectedIndex));
        }

        Suggestions.ItemsSource = rows;
        var empty = string.IsNullOrEmpty(Input.Text);
        Placeholder.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        RecentHeader.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ListSection.Visibility = rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var target = TickerParser.PeekGroup(Input.Text, _host.Settings.DisplayGroup).ToString(CultureInfo.InvariantCulture);
        GroupChip.SetResourceReference(Border.BackgroundProperty, "Group" + target);
        GroupChipText.SetResourceReference(TextBlock.ForegroundProperty, "Group" + target + "Text");
        GroupChipText.Text = "Группа " + target;
    }

    private void SetError(string text)
    {
        ErrorLine.Text = text;
        var visible = !string.IsNullOrEmpty(text);
        ErrorLine.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (visible)
            InputFrame.SetResourceReference(Border.BorderBrushProperty, "AppDanger");
        else
            InputFrame.BorderBrush = System.Windows.Media.Brushes.Transparent;
    }

    private static bool GroupSpecified(string text) =>
        TickerParser.TryParse(text, 1, out var parsed, out _) && parsed.GroupSpecified;

    private void UpdateStatus()
    {
        var state = _host.Connection.State;
        var connected = state == TickerLauncher.Ib.LinkState.Connected;
        var connecting = state == TickerLauncher.Ib.LinkState.Connecting;
        StatusLine.Text = ConnectionText.Footer(connected, connecting, _host.Settings.Port);
        StatusDot.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, connected ? "AppSuccess" : connecting ? "AppWarning" : "AppDanger");
    }

    private void PositionOnActiveMonitor()
    {
        var screen = _previous == IntPtr.Zero
            ? System.Windows.Forms.Screen.FromPoint(System.Windows.Forms.Cursor.Position)
            : System.Windows.Forms.Screen.FromHandle(_previous);
        var bounds = screen.WorkingArea;
        var dpi = VisualTreeHelper.GetDpi(this);
        var scaleX = dpi.DpiScaleX <= 0 ? 1 : dpi.DpiScaleX;
        var scaleY = dpi.DpiScaleY <= 0 ? 1 : dpi.DpiScaleY;
        Left = bounds.Left / scaleX + (bounds.Width / scaleX - ActualWidth) / 2;
        Top = bounds.Top / scaleY + bounds.Height / scaleY * 0.22;
    }

    private sealed record SuggestionRow(string Text, string Name, string Exchange, bool Selected);
}
