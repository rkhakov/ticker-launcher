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
        new("primary", "#2F5FE0", "#FFFFFF"),
        new("primary-hover", "#244BB8", "#FFFFFF"),
        new("primary-pressed", "#1C3C96", "#FFFFFF"),
        new("primary-disabled", "#2A2A34", "#D0D0D8"),
        new("primary-focused", "#2F5FE0", "#FFFFFF"),
        new("secondary", "#2A2A34", "#F4F4F6"),
        new("secondary-hover", "#3A3A48", "#FFFFFF"),
        new("secondary-pressed", "#23232C", "#F4F4F6"),
        new("secondary-disabled", "#222228", "#C8C8D2"),
        new("secondary-focused", "#2A2A34", "#F4F4F6")
    ];

    private static readonly Pair[] LightButtons =
    [
        new("primary", "#1E4FCC", "#FFFFFF"),
        new("primary-hover", "#173E9E", "#FFFFFF"),
        new("primary-pressed", "#12307A", "#FFFFFF"),
        new("primary-disabled", "#E6E6EC", "#3A3A44"),
        new("primary-focused", "#1E4FCC", "#FFFFFF"),
        new("secondary", "#FFFFFF", "#1A1A1E"),
        new("secondary-hover", "#E4EAF6", "#1A1A1E"),
        new("secondary-pressed", "#D4DEF2", "#1A1A1E"),
        new("secondary-disabled", "#E6E6EC", "#3A3A44"),
        new("secondary-focused", "#FFFFFF", "#1A1A1E")
    ];

    private static readonly Pair[] DarkText =
    [
        new("body", "#16161C", "#F4F4F6"),
        new("muted", "#16161C", "#C2C2CC"),
        new("danger", "#16161C", "#FFB4AA"),
        new("row", "#2E3648", "#F4F4F6")
    ];

    private static readonly Pair[] LightText =
    [
        new("body", "#F7F6F3", "#1A1A1E"),
        new("muted", "#F7F6F3", "#3E3E48"),
        new("danger", "#F7F6F3", "#9F1C14"),
        new("row", "#E4EAF6", "#1A1A1E")
    ];
}
