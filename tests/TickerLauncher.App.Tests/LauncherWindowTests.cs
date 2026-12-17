using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TickerLauncher.App.Windows;
using TickerLauncher.Core.Text;
using TickerLauncher.Ib;
using Xunit;
using Key = System.Windows.Input.Key;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
public class LauncherWindowTests
{
    [Fact]
    public void Typing_after_an_error_clears_the_error_row_and_the_red_frame() => SettingsWindowTests.OnWpf(dir =>
    {
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        try
        {
            launcher.Show();
            var input = (System.Windows.Controls.TextBox)launcher.FindName("Input");
            var error = (TextBlock)launcher.FindName("ErrorLine");
            var frame = (Border)launcher.FindName("InputFrame");
            input.Text = "!!";
            SettingsWindowTests.Press(input, Key.Enter);
            SettingsWindowTests.WaitUntil(() => error.Visibility == Visibility.Visible, TimeSpan.FromSeconds(5), "the error row");
            Assert.NotEqual("", error.Text);
            Assert.NotEqual(Colors.Transparent, ColorOf(frame.BorderBrush));

            input.Text = "AAPL";

            Assert.Equal("", error.Text);
            Assert.Equal(Visibility.Collapsed, error.Visibility);
            Assert.Equal(Colors.Transparent, ColorOf(frame.BorderBrush));
        }
        finally
        {
            launcher.Close();
        }
    });

    [Fact]
    public void Closing_renders_the_popup_transparent_before_hiding_it() => SettingsWindowTests.OnWpf(dir =>
    {
        // A layered window (AllowsTransparency) shows its last rendered frame again on the next Show,
        // before WPF renders the new one. That frame must be empty, or the old popup flashes on reopen.
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        try
        {
            var shell = (FrameworkElement)launcher.FindName("Shell");
            // A slow machine may not render two frames within the usual fallback; this test is about the frames.
            launcher.CloseFallback = TimeSpan.FromSeconds(10);
            launcher.Open(IntPtr.Zero);
            SettingsWindowTests.WaitUntil(() => shell.Opacity >= 1, TimeSpan.FromSeconds(5), "the fade-in");

            var frames = 0;
            double? opacityAtHide = null;
            int? framesAtHide = null;
            EventHandler count = (_, _) => frames++;
            launcher.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is false)
                {
                    opacityAtHide = shell.Opacity;
                    framesAtHide = frames;
                }
            };
            CompositionTarget.Rendering += count;
            try
            {
                SettingsWindowTests.Press((UIElement)launcher.FindName("Input"), Key.Escape);
                SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");
            }
            finally
            {
                CompositionTarget.Rendering -= count;
            }

            Assert.Equal(0, opacityAtHide);
            // Rendering fires before its frame is drawn: the transparent frame is out only by the second one.
            Assert.True(framesAtHide >= 2, $"the popup was hidden after {framesAtHide} rendered frames");
        }
        finally
        {
            launcher.Close();
        }
    });

    [Fact]
    public void Reopening_while_the_popup_closes_keeps_it_open() => SettingsWindowTests.OnWpf(dir =>
    {
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        try
        {
            var shell = (FrameworkElement)launcher.FindName("Shell");
            launcher.Open(IntPtr.Zero);
            SettingsWindowTests.WaitUntil(() => shell.Opacity >= 1, TimeSpan.FromSeconds(5), "the fade-in");

            SettingsWindowTests.Press((UIElement)launcher.FindName("Input"), Key.Escape);
            launcher.Open(IntPtr.Zero);
            var until = DateTime.UtcNow.AddMilliseconds(400);
            SettingsWindowTests.WaitUntil(() => DateTime.UtcNow >= until, TimeSpan.FromSeconds(5), "a pending close");

            Assert.True(launcher.IsVisible);
            Assert.Equal(1, shell.Opacity);

            // The reopened popup still takes keys and closes.
            SettingsWindowTests.Press((UIElement)launcher.FindName("Input"), Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");
        }
        finally
        {
            launcher.Close();
        }
    });

    [Fact]
    public void Hotkey_pressed_while_the_popup_is_in_front_keeps_the_window_to_return_to() => SettingsWindowTests.OnWpf(dir =>
    {
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        var other = OtherWindow();
        try
        {
            var tws = other.Handle;
            launcher.Open(tws);
            var popup = new System.Windows.Interop.WindowInteropHelper(launcher).Handle;

            // The hotkey handler passes the foreground window, which is now the popup itself.
            launcher.Open(popup);

            Assert.Equal(tws, launcher.ReturnFocusTo);
        }
        finally
        {
            launcher.Close();
            other.Dispose();
        }
    });

    [Fact]
    public void Closing_with_focus_to_return_hides_the_popup_once() => SettingsWindowTests.OnWpf(dir =>
    {
        // Focus goes back while the popup is still shown, which deactivates it inside ClosePopup.
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        var other = OtherWindow();
        try
        {
            var shell = (FrameworkElement)launcher.FindName("Shell");
            launcher.Open(other.Handle);
            SettingsWindowTests.WaitUntil(() => shell.Opacity >= 1, TimeSpan.FromSeconds(5), "the fade-in");
            var hides = 0;
            launcher.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is false)
                    hides++;
            };

            SettingsWindowTests.Press((UIElement)launcher.FindName("Input"), Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");
            var until = DateTime.UtcNow.AddMilliseconds(300);
            SettingsWindowTests.WaitUntil(() => DateTime.UtcNow >= until, TimeSpan.FromSeconds(5), "late callbacks");

            Assert.Equal(1, hides);
            Assert.False(launcher.IsVisible);
        }
        finally
        {
            launcher.Close();
            other.Dispose();
        }
    });

    [Fact]
    public void Escape_gives_focus_back_to_the_window_that_was_active_before() => SettingsWindowTests.OnWpf(dir =>
    {
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        var other = OtherWindow();
        var restored = new List<IntPtr>();
        launcher.RestoreFocus = restored.Add;
        try
        {
            var shell = (FrameworkElement)launcher.FindName("Shell");
            launcher.Open(other.Handle);
            SettingsWindowTests.WaitUntil(() => shell.Opacity >= 1, TimeSpan.FromSeconds(5), "the fade-in");

            SettingsWindowTests.Press((UIElement)launcher.FindName("Input"), Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");

            Assert.Equal([other.Handle], restored);
        }
        finally
        {
            launcher.Close();
            other.Dispose();
        }
    });

    [Fact]
    public void Clicking_away_closes_the_popup_and_leaves_focus_where_the_click_put_it() => SettingsWindowTests.OnWpf(dir =>
    {
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir));
        var other = OtherWindow();
        var restored = new List<IntPtr>();
        launcher.RestoreFocus = restored.Add;
        try
        {
            var shell = (FrameworkElement)launcher.FindName("Shell");
            launcher.Open(other.Handle);
            SettingsWindowTests.WaitUntil(() => shell.Opacity >= 1, TimeSpan.FromSeconds(5), "the fade-in");
            Wait(250); // past the guard against a deactivation caused by opening itself

            // What Windows raises when the user clicks another window: the popup was active and is not now.
            RaiseWindowEvent(launcher, "OnActivated");
            Wait(50);
            RaiseWindowEvent(launcher, "OnDeactivated");
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");

            Assert.Empty(restored);
        }
        finally
        {
            launcher.Close();
            other.Dispose();
        }
    });

    [Fact]
    public void A_launch_confirmed_after_the_popup_was_reopened_does_not_close_it() => SettingsWindowTests.OnWpf(dir =>
    {
        var launches = new List<TaskCompletionSource<LaunchResult>>();
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir, launch: Held(launches)));
        try
        {
            var input = OpenAndSubmit(launcher, "AAPL");
            SettingsWindowTests.Press(input, Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");
            Reopen(launcher);

            launches[0].SetResult(new LaunchResult(true, "AAPL", 1, 265598, "265598@SMART", LaunchError.None, "AAPL открыт в группе 1", Confirmed: true));
            Wait(1200); // a confirmed launch closed its popup 600 ms later, hidden after its transparent frame

            Assert.True(launcher.IsVisible, "the reopened popup was closed by the earlier launch");
            Assert.NotEqual("AAPL открыт в группе 1", ((TextBlock)launcher.FindName("StatusLine")).Text);
        }
        finally
        {
            Release(launches);
            launcher.Close();
        }
    });

    [Fact]
    public void A_confirmed_launch_shows_no_balloon() => SettingsWindowTests.OnWpf(dir =>
    {
        var launches = new List<TaskCompletionSource<LaunchResult>>();
        var host = SettingsWindowTests.NewHost(dir, launch: Held(launches));
        var balloons = new List<string>();
        host.Toast += balloons.Add;
        var launcher = new LauncherWindow(host);
        try
        {
            OpenAndSubmit(launcher, "AAPL");
            launches[0].SetResult(new LaunchResult(true, "AAPL", 1, 265598, "265598@SMART", LaunchError.None, "AAPL открыт в группе 1", Confirmed: true));
            SettingsWindowTests.WaitUntil(() => ((TextBlock)launcher.FindName("StatusLine")).Text == "AAPL открыт в группе 1", TimeSpan.FromSeconds(5), "the result line");

            Assert.Empty(balloons);
        }
        finally
        {
            Release(launches);
            launcher.Close();
        }
    });

    [Fact]
    public void A_failure_the_popup_shows_raises_no_balloon() => SettingsWindowTests.OnWpf(dir =>
    {
        var launches = new List<TaskCompletionSource<LaunchResult>>();
        var host = SettingsWindowTests.NewHost(dir, launch: Held(launches));
        var balloons = new List<string>();
        host.Toast += balloons.Add;
        var launcher = new LauncherWindow(host);
        try
        {
            OpenAndSubmit(launcher, "ZZZZ");
            launches[0].SetResult(LaunchResult.Fail(LaunchError.NotFound));
            var error = (TextBlock)launcher.FindName("ErrorLine");
            SettingsWindowTests.WaitUntil(() => error.Visibility == Visibility.Visible, TimeSpan.FromSeconds(5), "the error row");

            Assert.Empty(balloons);
        }
        finally
        {
            Release(launches);
            launcher.Close();
        }
    });

    [Fact]
    public void A_failure_after_the_popup_closed_shows_a_balloon() => SettingsWindowTests.OnWpf(dir =>
    {
        var launches = new List<TaskCompletionSource<LaunchResult>>();
        var host = SettingsWindowTests.NewHost(dir, launch: Held(launches));
        var balloons = new List<string>();
        host.Toast += balloons.Add;
        var launcher = new LauncherWindow(host);
        try
        {
            // Enter and then a click into TWS: the popup is gone before TWS answers.
            var input = OpenAndSubmit(launcher, "ZZZZ");
            SettingsWindowTests.Press(input, Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");

            var failure = LaunchResult.Fail(LaunchError.NotFound);
            launches[0].SetResult(failure);
            SettingsWindowTests.WaitUntil(() => balloons.Count > 0, TimeSpan.FromSeconds(5), "the balloon");

            Assert.Equal([failure.Message], balloons);
        }
        finally
        {
            Release(launches);
            launcher.Close();
        }
    });

    [Fact]
    public void A_launch_replaced_by_a_newer_one_shows_no_balloon() => SettingsWindowTests.OnWpf(dir =>
    {
        var launches = new List<TaskCompletionSource<LaunchResult>>();
        var host = SettingsWindowTests.NewHost(dir, launch: Held(launches));
        var balloons = new List<string>();
        host.Toast += balloons.Add;
        var launcher = new LauncherWindow(host);
        try
        {
            var input = OpenAndSubmit(launcher, "AAPL");
            SettingsWindowTests.Press(input, Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");
            Reopen(launcher);
            input.Text = "MSFT";
            SettingsWindowTests.Press(input, Key.Enter);

            // It had reached TWS before it was replaced, so it still finishes with a result, here one
            // that would show a balloon had it not been replaced.
            launches[0].SetResult(new LaunchResult(true, "AAPL", 1, 265598, "265598@SMART", LaunchError.None, "TWS не подтвердил — окна не привязаны к группе 1?"));
            Wait(100);

            Assert.Empty(balloons);
        }
        finally
        {
            Release(launches);
            launcher.Close();
        }
    });

    [Fact]
    public void The_reopened_popup_takes_Enter_while_the_earlier_launch_still_runs() => SettingsWindowTests.OnWpf(dir =>
    {
        var launches = new List<TaskCompletionSource<LaunchResult>>();
        var tokens = new List<CancellationToken>();
        var launcher = new LauncherWindow(SettingsWindowTests.NewHost(dir, launch: Held(launches, tokens)));
        try
        {
            var input = OpenAndSubmit(launcher, "AAPL");
            SettingsWindowTests.Press(input, Key.Escape);
            SettingsWindowTests.WaitUntil(() => !launcher.IsVisible, TimeSpan.FromSeconds(5), "the popup to hide");
            Reopen(launcher);

            input.Text = "MSFT";
            SettingsWindowTests.Press(input, Key.Enter);

            Assert.Equal(2, launches.Count);
            // The earlier launch is cancelled: the ticker typed last is the one TWS shows.
            Assert.True(tokens[0].IsCancellationRequested);
            Assert.False(tokens[1].IsCancellationRequested);
        }
        finally
        {
            Release(launches);
            launcher.Close();
        }
    });

    private static System.Windows.Controls.TextBox OpenAndSubmit(LauncherWindow launcher, string text)
    {
        Reopen(launcher);
        var input = (System.Windows.Controls.TextBox)launcher.FindName("Input");
        input.Text = text;
        SettingsWindowTests.Press(input, Key.Enter);
        return input;
    }

    private static void Reopen(LauncherWindow launcher)
    {
        var shell = (FrameworkElement)launcher.FindName("Shell");
        launcher.Open(IntPtr.Zero);
        SettingsWindowTests.WaitUntil(() => shell.Opacity >= 1, TimeSpan.FromSeconds(5), "the fade-in");
    }

    /// <summary>Launches that wait until the test finishes them.</summary>
    private static Func<string, CancellationToken, Task<LaunchResult>> Held(List<TaskCompletionSource<LaunchResult>> launches, List<CancellationToken>? tokens = null) => (_, token) =>
    {
        var launch = new TaskCompletionSource<LaunchResult>();
        launches.Add(launch);
        tokens?.Add(token);
        return launch.Task;
    };

    private static void Release(List<TaskCompletionSource<LaunchResult>> launches)
    {
        foreach (var launch in launches)
            launch.TrySetResult(LaunchResult.Fail(LaunchError.NotConnected));
        Wait(50);
    }

    private static void Wait(int milliseconds)
    {
        var until = DateTime.UtcNow.AddMilliseconds(milliseconds);
        SettingsWindowTests.WaitUntil(() => DateTime.UtcNow >= until, TimeSpan.FromSeconds(10), milliseconds + " ms");
    }

    private static void RaiseWindowEvent(Window window, string method) =>
        typeof(Window).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic, [typeof(EventArgs)])!
            .Invoke(window, [EventArgs.Empty]);

    // A small visible Win32 window standing in for TWS: a real handle to give focus back to.
    // (A WPF Window would pick up the WPF-UI window style from the app resources.)
    private static System.Windows.Interop.HwndSource OtherWindow() =>
        new(new System.Windows.Interop.HwndSourceParameters("stand-in", 120, 80)
        {
            WindowStyle = unchecked((int)0x90000000), // WS_POPUP | WS_VISIBLE
            PositionX = 0,
            PositionY = 0
        });

    private static System.Windows.Media.Color? ColorOf(System.Windows.Media.Brush? brush) => (brush as SolidColorBrush)?.Color;
}
