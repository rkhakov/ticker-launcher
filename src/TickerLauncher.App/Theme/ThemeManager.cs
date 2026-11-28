using System.Windows.Media;
using Microsoft.Win32;
using TickerLauncher.Core.Theme;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using Wpf.Ui.Markup;

namespace TickerLauncher.App.Theme;

public static class ThemeManager
{
    private static string? _currentTheme;
    private static bool _subscribed;

    /// <summary>Test seam: whether Windows currently uses the dark theme.</summary>
    internal static Func<bool> SystemIsDark { get; set; } = () =>
    {
        // ApplicationThemeManager.GetSystemTheme returns WPF-UI's cached copy, which only its Apply refreshes.
        SystemThemeManager.UpdateSystemThemeCache();
        return SystemThemeManager.GetCachedSystemTheme() != SystemTheme.Light;
    };

    /// <summary>The theme resolved by the last Apply (true = light).</summary>
    internal static bool? AppliedLight { get; private set; }

    /// <summary>"light" is light, "dark" (and anything unknown or null) is dark, "system" follows Windows.</summary>
    public static bool Resolve(string? theme, bool systemIsDark)
    {
        if (string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase))
            return true;
        if (string.Equals(theme, "system", StringComparison.OrdinalIgnoreCase))
            return !systemIsDark;
        return false;
    }

    public static void EnsureResources(System.Windows.Application app)
    {
        var merged = app.Resources.MergedDictionaries;
        // ApplicationThemeManager.Apply replaces the ThemesDictionary with a plain dictionary of the
        // same Source. Adding a second one would pin that theme: the last merged dictionary wins.
        if (!merged.Any(item => item is ThemesDictionary
                || item.Source?.OriginalString.Contains("Wpf.Ui;component/Resources/Theme/", StringComparison.OrdinalIgnoreCase) == true))
            merged.Add(new ThemesDictionary { Theme = ApplicationTheme.Dark });
        if (!merged.OfType<ControlsDictionary>().Any())
            merged.Add(new ControlsDictionary());
    }

    public static void Apply(string? theme)
    {
        Subscribe();
        _currentTheme = theme;
        var light = Resolve(theme, SystemIsDark());
        AppliedLight = light;
        var appTheme = light ? ApplicationTheme.Light : ApplicationTheme.Dark;

        // Accent first: swapping the theme dictionary makes open windows re-read theme brushes such as
        // the checked radio button fill, and those keep the accent colours present at that moment.
        PinAccent(light);
        ApplicationThemeManager.Apply(appTheme, WindowBackdropType.Mica, false);

        var surfaces = UiPalette.Surfaces(light);
        Set("TextFillColorSecondaryBrush", surfaces["TextSecondary"]);
        Set("TextFillColorTertiaryBrush", surfaces["TextTertiary"]);
        Set("AppAccent", UiPalette.Accent(light));
        Set("AppTextSecondary", surfaces["TextSecondary"]);
        Set("AppTextTertiary", surfaces["TextTertiary"]);
        Set("AppDanger", surfaces["Danger"]);
        Set("AppSuccess", surfaces["Success"]);
        Set("AppWarning", surfaces["Warning"]);
        for (var group = 1; group <= 7; group++)
        {
            Set("Group" + group, UiPalette.GroupFill(group));
            Set("Group" + group + "Text", UiPalette.GroupText(group));
        }
    }

    // Given one accent colour, WPF-UI derives lighter shades for dark (fills #D3F1FF, white links) and
    // darker ones for light. Every variant is the fixed accent instead; the theme brushes of the
    // controls (checked radio, On toggle, links, focused field) are built from these keys. Hover,
    // pressed and the text on accent fills come from the UiPalette pairs the contrast tests check.
    private static void PinAccent(bool light)
    {
        var accent = ToColor(UiPalette.Accent(light));
        ApplicationAccentColorManager.Apply(accent, accent, accent, accent);
        var states = UiPalette.ButtonStates(light).ToDictionary(pair => pair.State);
        SetColor("AccentFillColorSecondary", states["primary-hover"].Background);
        Set("AccentFillColorSecondaryBrush", states["primary-hover"].Background);
        SetColor("AccentFillColorTertiary", states["primary-pressed"].Background);
        Set("AccentFillColorTertiaryBrush", states["primary-pressed"].Background);
        // Text on accent fills. Pressed accent text uses the secondary one, which WPF-UI makes half transparent.
        SetColor("TextOnAccentFillColorPrimary", UiPalette.OnAccent(light));
        SetColor("TextOnAccentFillColorSecondary", UiPalette.OnAccent(light));
    }

    /// <summary>
    /// Re-applies the theme if the selected theme is "system" and Windows switched between light and
    /// dark. Windows reports many other changes the same way (wallpaper, accent). Runs on the UI thread.
    /// </summary>
    internal static void ReapplyIfSystem()
    {
        if (!string.Equals(_currentTheme, "system", StringComparison.OrdinalIgnoreCase))
            return;
        if (Resolve(_currentTheme, SystemIsDark()) == AppliedLight)
            return;
        Apply(_currentTheme);
    }

    // One app-level subscription, made by the first Apply. SystemThemeWatcher is not used: it is
    // per-window and overrides an explicit dark or light choice and the fixed accent.
    private static void Subscribe()
    {
        if (_subscribed)
            return;
        _subscribed = true;
        SystemEvents.UserPreferenceChanged += (_, args) =>
        {
            if (args.Category is not (UserPreferenceCategory.General or UserPreferenceCategory.VisualStyle))
                return;
            System.Windows.Application.Current?.Dispatcher.BeginInvoke(ReapplyIfSystem);
        };
    }

    private static System.Windows.Media.Color ToColor(string hex) => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);

    private static void Set(string key, string hex)
    {
        System.Windows.Application.Current.Resources[key] = new SolidColorBrush(ToColor(hex));
    }

    private static void SetColor(string key, string hex)
    {
        System.Windows.Application.Current.Resources[key] = ToColor(hex);
    }
}
