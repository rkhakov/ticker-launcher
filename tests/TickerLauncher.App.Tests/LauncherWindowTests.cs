using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using TickerLauncher.App.Windows;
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
