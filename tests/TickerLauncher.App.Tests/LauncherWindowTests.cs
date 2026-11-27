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

    private static System.Windows.Media.Color? ColorOf(System.Windows.Media.Brush? brush) => (brush as SolidColorBrush)?.Color;
}
