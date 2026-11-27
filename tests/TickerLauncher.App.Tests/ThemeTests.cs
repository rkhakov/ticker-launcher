using TickerLauncher.App.Theme;
using Xunit;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
public class ThemeTests
{
    [Theory]
    [InlineData("light", true, true)] [InlineData("light", false, true)]
    [InlineData("dark", false, false)] [InlineData("dark", true, false)]
    [InlineData("system", false, true)] [InlineData("system", true, false)] [InlineData(null, true, false)]
    public void Resolves_theme(string? theme, bool systemIsDark, bool expectedLight) =>
        Assert.Equal(expectedLight, ThemeManager.Resolve(theme, systemIsDark));

    [Fact]
    public void EnsureResources_after_a_theme_switch_keeps_the_theme_switchable()
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);
                ThemeManager.Apply("dark");
                ThemeManager.EnsureResources(app);

                ThemeManager.Apply("light");
                Assert.True(Lightness(app) > 0.5, "the light theme did not reach ApplicationBackgroundBrush");
                ThemeManager.Apply("dark");
                Assert.True(Lightness(app) < 0.5, "the dark theme did not reach ApplicationBackgroundBrush");
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }, TimeSpan.FromSeconds(30)));
        Assert.Null(error?.ToString());
    }

    [Fact]
    public void Accent_brushes_in_an_open_window_follow_a_theme_switch()
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            System.Windows.Window? window = null;
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);
                ThemeManager.Apply("dark");
                // A checked radio button is filled with the accent (its Background), as «Paper (7497)» on «Подключение».
                var radio = new System.Windows.Controls.RadioButton { Content = "Paper", IsChecked = true };
                window = new System.Windows.Window { Content = radio, Width = 160, Height = 100, ShowInTaskbar = false };
                window.Show();
                Assert.Equal(AccentPrimary(app), ((System.Windows.Media.SolidColorBrush)radio.Background).Color);

                ThemeManager.Apply("light");
                Assert.Equal(AccentPrimary(app), ((System.Windows.Media.SolidColorBrush)radio.Background).Color);

                ThemeManager.Apply("dark");
                Assert.Equal(AccentPrimary(app), ((System.Windows.Media.SolidColorBrush)radio.Background).Color);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                window?.Close();
            }
        }, TimeSpan.FromSeconds(30)));
        Assert.Null(error?.ToString());

        static System.Windows.Media.Color AccentPrimary(System.Windows.Application app) => (System.Windows.Media.Color)app.Resources["SystemAccentColorPrimary"];
    }

    private static double Lightness(System.Windows.Application app)
    {
        var color = ((System.Windows.Media.SolidColorBrush)app.Resources["ApplicationBackgroundBrush"]).Color;
        return (color.R + color.G + color.B) / (3 * 255.0);
    }

    [Fact]
    public void System_theme_change_reapplies_only_when_theme_is_system()
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            var original = ThemeManager.SystemIsDark;
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);
                var systemDark = true;
                ThemeManager.SystemIsDark = () => systemDark;

                ThemeManager.Apply("dark");
                systemDark = false;
                ThemeManager.ReapplyIfSystem();
                Assert.False(ThemeManager.AppliedLight);

                systemDark = true;
                ThemeManager.Apply("system");
                Assert.False(ThemeManager.AppliedLight);
                systemDark = false;
                ThemeManager.ReapplyIfSystem();
                Assert.True(ThemeManager.AppliedLight);

                ThemeManager.Apply("system");
                ThemeManager.Apply("system");
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                ThemeManager.SystemIsDark = original;
            }
        }, TimeSpan.FromSeconds(30)));
        Assert.Null(error?.ToString());
    }
}
