using System.Windows;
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
    internal static Func<bool> SystemIsDark { get; set; } = () => ApplicationThemeManager.GetSystemTheme() != SystemTheme.Light;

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
        if (!merged.Any(item => item.Source?.OriginalString.Contains("Controls.xaml", StringComparison.OrdinalIgnoreCase) == true))
        {
            merged.Add(new ResourceDictionary
            {
                Source = new Uri("pack://application:,,,/TickerLauncher;component/Theme/Controls.xaml", UriKind.Absolute)
            });
        }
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
        ApplicationAccentColorManager.Apply(ToColor(UiPalette.Accent(light)), appTheme);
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

        ApplyLegacy(light, surfaces);
    }

    /// <summary>Re-applies the theme if the selected theme is "system". Runs on the UI thread.</summary>
    internal static void ReapplyIfSystem()
    {
        if (string.Equals(_currentTheme, "system", StringComparison.OrdinalIgnoreCase))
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

    // Keys used by the old windows until tasks 5-9 replace them; task 10 deletes this.
    private static void ApplyLegacy(bool light, IReadOnlyDictionary<string, string> surfaces)
    {
        var accent = UiPalette.Accent(light);
        Set("Card", surfaces["Background"]);
        Set("Section", surfaces["Card"]);
        Set("CardBorder", surfaces["Divider"]);
        Set("Text", surfaces["Text"]);
        Set("Muted", surfaces["TextSecondary"]);
        Set("Accent", accent);
        Set("Input", surfaces["Card"]);
        Set("InputBorder", surfaces["TextTertiary"]);
        Set("Row", surfaces["Card"]);
        Set("RowHover", surfaces["CardHover"]);
        Set("RowSelected", light ? "#DCEBF8" : "#1F3A4D");
        Set("Danger", surfaces["Danger"]);
        Set("Ok", surfaces["Success"]);
        Set("FocusRing", accent);
        Set("ScrollTrack", surfaces["Background"]);
        Set("ScrollThumb", surfaces["TextTertiary"]);
        Set("ScrollThumbHover", surfaces["TextSecondary"]);

        var states = UiPalette.ButtonStates(light).Concat(UiPalette.DisabledStates(light)).ToDictionary(pair => pair.State);
        Paint("Primary", "primary", states);
        Paint("Secondary", "secondary", states);
    }

    private static void Paint(string name, string prefix, Dictionary<string, UiPalette.Pair> states)
    {
        foreach (var (suffix, state) in new[] { ("", ""), ("Hover", "-hover"), ("Pressed", "-pressed"), ("Disabled", "-disabled") })
        {
            var pair = states[prefix + state];
            Set(name + suffix + "Bg", pair.Background);
            Set(name + suffix + "Fg", pair.Foreground);
        }
    }

    private static System.Windows.Media.Color ToColor(string hex) => (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);

    private static void Set(string key, string hex)
    {
        System.Windows.Application.Current.Resources[key] = new SolidColorBrush(ToColor(hex));
    }
}
