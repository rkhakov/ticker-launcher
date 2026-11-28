using TickerLauncher.App.Theme;
using TickerLauncher.Core.Theme;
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
                Assert.Equal(Hex(UiPalette.Accent(false)), Hex(radio.Background));

                ThemeManager.Apply("light");
                Assert.Equal(Hex(UiPalette.Accent(true)), Hex(radio.Background));

                ThemeManager.Apply("dark");
                Assert.Equal(Hex(UiPalette.Accent(false)), Hex(radio.Background));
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
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    [Fact]
    public void Apply_pins_the_wpf_ui_accent_to_the_fixed_accent_in_both_themes()
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);
                foreach (var theme in new[] { "dark", "light", "dark" })
                {
                    ThemeManager.Apply(theme);
                    var light = theme == "light";
                    var accent = UiPalette.Accent(light);
                    var states = UiPalette.ButtonStates(light).ToDictionary(pair => pair.State);
                    void Check(string key, string expected, object? actual) =>
                        Assert.Equal(theme + " " + key + " " + Hex(expected), theme + " " + key + " " + Hex(actual));

                    // Fills: accent buttons, the On toggle, checked boxes. Unpinned, WPF-UI lightens them in dark (#D3F1FF).
                    Check("AccentFillColorDefaultBrush", accent, app.Resources["AccentFillColorDefaultBrush"]);
                    Check("AccentFillColorSecondaryBrush", states["primary-hover"].Background, app.Resources["AccentFillColorSecondaryBrush"]);
                    Check("AccentFillColorTertiaryBrush", states["primary-pressed"].Background, app.Resources["AccentFillColorTertiaryBrush"]);
                    Check("TextOnAccentFillColorPrimary", UiPalette.OnAccent(light), app.Resources["TextOnAccentFillColorPrimary"]);
                    // Links and accent text. Unpinned, the dark link is plain white.
                    Check("HyperlinkButtonForeground", accent, app.TryFindResource("HyperlinkButtonForeground"));
                    Check("AccentTextFillColorPrimaryBrush", accent, app.Resources["AccentTextFillColorPrimaryBrush"]);
                    // The variants theme brushes are built from: the checked radio, the selection bar, the focused field border.
                    foreach (var key in new[] { "SystemAccentColor", "SystemAccentColorPrimary", "SystemAccentColorSecondary", "SystemAccentColorTertiary" })
                        Check(key, accent, app.Resources[key]);
                    Check("NavigationViewSelectionIndicatorForeground", accent, app.TryFindResource("NavigationViewSelectionIndicatorForeground"));
                    Check("TextControlFocusedBorderBrush", accent, app.TryFindResource("TextControlFocusedBorderBrush"));
                }
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }, TimeSpan.FromSeconds(30)));
        // Rethrown as is: Assert.Null(error?.ToString()) cut the message to a few words.
        if (error != null)
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(error).Throw();
    }

    private static string Hex(object? value) => value switch
    {
        string text => ((System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(text)).ToString(),
        System.Windows.Media.Color color => color.ToString(),
        System.Windows.Media.SolidColorBrush brush when brush.Opacity < 1 => brush.Color + " opacity " + brush.Opacity,
        System.Windows.Media.SolidColorBrush brush => brush.Color.ToString(),
        _ => "not a colour: " + (value?.GetType().Name ?? "null")
    };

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

    [Fact]
    public void The_system_theme_check_reads_windows_not_the_cached_copy()
    {
        // ApplicationThemeManager.GetSystemTheme returns WPF-UI's cached copy, which only Apply refreshes.
        // With re-apply skipped while the theme is unchanged, a stale copy would never be refreshed.
        Wpf.Ui.Appearance.SystemThemeManager.UpdateSystemThemeCache();
        var real = Wpf.Ui.Appearance.SystemThemeManager.GetCachedSystemTheme();
        var cache = typeof(Wpf.Ui.Appearance.SystemThemeManager).GetField("_cachedTheme",
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        Assert.True(cache != null, "WPF-UI renamed SystemThemeManager._cachedTheme: check that GetSystemTheme still returns a cache");
        var stale = real == Wpf.Ui.Appearance.SystemTheme.Light ? Wpf.Ui.Appearance.SystemTheme.Dark : Wpf.Ui.Appearance.SystemTheme.Light;
        cache!.SetValue(null, stale);
        try
        {
            Assert.Equal(real != Wpf.Ui.Appearance.SystemTheme.Light, ThemeManager.SystemIsDark());
        }
        finally
        {
            Wpf.Ui.Appearance.SystemThemeManager.UpdateSystemThemeCache();
        }
    }

    [Fact]
    public void A_windows_setting_change_that_keeps_the_theme_leaves_the_resources_alone()
    {
        // Windows reports many changes this way (wallpaper, accent, sound scheme). Swapping the theme
        // dictionaries for each one makes every open window re-read its brushes for nothing.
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
                ThemeManager.Apply("system");
                var accent = app.Resources["AppAccent"];

                ThemeManager.ReapplyIfSystem();
                Assert.Same(accent, app.Resources["AppAccent"]);

                systemDark = false;
                ThemeManager.ReapplyIfSystem();
                Assert.NotSame(accent, app.Resources["AppAccent"]);
                Assert.True(ThemeManager.AppliedLight);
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
