namespace TickerLauncher.Core.Theme;

/// <summary>
/// Colors for every interactive state. Button pairs are checked against WCAG AA
/// (4.5:1) by the unit tests. Group 1 is the pink chain and group 4 is the green
/// chain from the TWS display-group screenshot; the other chips follow that same
/// chain order (pink, blue, purple, green, gold, orange, gray).
/// </summary>
public static class UiPalette
{
    public const double MinimumContrast = 4.5;

    public readonly record struct Pair(string State, string Background, string Foreground);

    public static IReadOnlyList<Pair> ButtonStates(bool light) => light ? LightButtons : DarkButtons;

    public static IReadOnlyList<Pair> SurfaceText(bool light) => light ? LightText : DarkText;

    /// <summary>Disabled states are exempt from the contrast requirement.</summary>
    public static IReadOnlyList<Pair> DisabledStates(bool light) => light ? LightDisabled : DarkDisabled;

    public static string Accent(bool light) => light ? "#005FB8" : "#60CDFF";

    public static string OnAccent(bool light) => light ? "#FFFFFF" : "#000000";

    public static IReadOnlyDictionary<string, string> Surfaces(bool light) => light ? LightSurfaces : DarkSurfaces;

    public static string GroupFill(int group) => group switch
    {
        1 => "#E11D74",
        2 => "#1E6FE0",
        3 => "#7A3EBE",
        4 => "#187A3C",
        5 => "#C49200",
        6 => "#D46512",
        _ => "#5C6570"
    };

    public static string GroupText(int group) => group is 5 or 6 ? "#1A1A1E" : "#FFFFFF";

    public static IEnumerable<Pair> GroupChips()
    {
        for (var group = 1; group <= 7; group++)
            yield return new Pair("group " + group, GroupFill(group), GroupText(group));
    }

    public static double Contrast(string background, string foreground)
    {
        var lighter = Math.Max(Luminance(background), Luminance(foreground));
        var darker = Math.Min(Luminance(background), Luminance(foreground));
        return (lighter + 0.05) / (darker + 0.05);
    }

    private static double Luminance(string hex)
    {
        var color = hex.Trim().TrimStart('#');
        var r = Channel(color[..2]);
        var g = Channel(color.Substring(2, 2));
        var b = Channel(color.Substring(4, 2));
        return 0.2126 * r + 0.7152 * g + 0.0722 * b;
    }

    private static double Channel(string hex)
    {
        var value = Convert.ToInt32(hex, 16) / 255d;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static readonly Pair[] DarkButtons =
    [
        new("primary", "#60CDFF", "#000000"),
        new("primary-hover", "#7AD6FF", "#000000"),
        new("primary-pressed", "#4FB8E6", "#000000"),
        new("primary-focused", "#60CDFF", "#000000"),
        new("secondary", "#2B2B2B", "#FFFFFF"),
        new("secondary-hover", "#323232", "#FFFFFF"),
        new("secondary-pressed", "#262626", "#FFFFFF"),
        new("secondary-focused", "#2B2B2B", "#FFFFFF")
    ];

    private static readonly Pair[] LightButtons =
    [
        new("primary", "#005FB8", "#FFFFFF"),
        new("primary-hover", "#0A6BC8", "#FFFFFF"),
        new("primary-pressed", "#004A92", "#FFFFFF"),
        new("primary-focused", "#005FB8", "#FFFFFF"),
        new("secondary", "#FFFFFF", "#1A1A1A"),
        new("secondary-hover", "#F6F6F6", "#1A1A1A"),
        new("secondary-pressed", "#EDEDED", "#1A1A1A"),
        new("secondary-focused", "#FFFFFF", "#1A1A1A")
    ];

    private static readonly Pair[] DarkDisabled =
    [
        new("primary-disabled", "#3A3A3A", "#8A8A8A"),
        new("secondary-disabled", "#252525", "#7A7A7A")
    ];

    private static readonly Pair[] LightDisabled =
    [
        new("primary-disabled", "#E0E0E0", "#8A8A8A"),
        new("secondary-disabled", "#F5F5F5", "#9A9A9A")
    ];

    private static readonly Pair[] DarkText =
    [
        new("body", "#202020", "#FFFFFF"),
        new("muted", "#202020", "#C5C5C5"),
        new("danger", "#202020", "#FF99A4"),
        new("row", "#323232", "#FFFFFF")
    ];

    private static readonly Pair[] LightText =
    [
        new("body", "#F3F3F3", "#1A1A1A"),
        new("muted", "#F3F3F3", "#5D5D5D"),
        new("danger", "#F3F3F3", "#C42B1C"),
        new("row", "#F6F6F6", "#1A1A1A")
    ];

    private static readonly Dictionary<string, string> DarkSurfaces = new()
    {
        ["Background"] = "#202020", ["Card"] = "#2B2B2B", ["CardHover"] = "#323232",
        ["Text"] = "#FFFFFF", ["TextSecondary"] = "#C5C5C5", ["TextTertiary"] = "#9D9D9D",
        ["Danger"] = "#FF99A4", ["Success"] = "#6CCB5F", ["Warning"] = "#FCE100", ["Divider"] = "#3A3A3A"
    };

    private static readonly Dictionary<string, string> LightSurfaces = new()
    {
        ["Background"] = "#F3F3F3", ["Card"] = "#FFFFFF", ["CardHover"] = "#F6F6F6",
        ["Text"] = "#1A1A1A", ["TextSecondary"] = "#5D5D5D", ["TextTertiary"] = "#6B6B6B",
        ["Danger"] = "#C42B1C", ["Success"] = "#0F7B0F", ["Warning"] = "#9D5D00", ["Divider"] = "#E5E5E5"
    };
}
