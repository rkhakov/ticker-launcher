using System.Windows.Media;
using TickerLauncher.Core.Theme;

namespace TickerLauncher.App.Theme;

public static class ThemeManager
{
    public static void Apply(string? theme)
    {
        var light = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        if (light)
            ApplyLight();
        else
            ApplyDark();

        for (var group = 1; group <= 7; group++)
        {
            Set("Group" + group, UiPalette.GroupFill(group));
            Set("Group" + group + "Text", UiPalette.GroupText(group));
        }
    }

    private static void ApplyDark()
    {
        Set("Card", "#16161C");
        Set("Section", "#1E1E26");
        Set("CardBorder", "#3A3A46");
        Set("Text", "#F4F4F6");
        Set("Muted", "#C2C2CC");
        Set("Accent", "#9EBBFF");
        Set("Input", "#121218");
        Set("InputBorder", "#4A4A58");
        Set("Row", "#26262E");
        Set("RowHover", "#34343E");
        Set("RowSelected", "#2E3648");
        Set("Danger", "#FFB4AA");
        Set("Ok", "#8EE0B2");
        Set("FocusRing", "#9EBBFF");
        Set("ScrollTrack", "#16161C");
        Set("ScrollThumb", "#5A5A68");
        Set("ScrollThumbHover", "#8E8E9C");
        Paint("Primary", "#2F5FE0", "#FFFFFF", "#244BB8", "#FFFFFF", "#1C3C96", "#FFFFFF", "#2A2A34", "#D0D0D8");
        Paint("Secondary", "#2A2A34", "#F4F4F6", "#3A3A48", "#FFFFFF", "#23232C", "#F4F4F6", "#222228", "#C8C8D2");
    }

    private static void ApplyLight()
    {
        Set("Card", "#F7F6F3");
        Set("Section", "#FFFFFF");
        Set("CardBorder", "#D9D4CB");
        Set("Text", "#1A1A1E");
        Set("Muted", "#3E3E48");
        Set("Accent", "#1E4FCC");
        Set("Input", "#FFFFFF");
        Set("InputBorder", "#B7B3AA");
        Set("Row", "#F1EFEA");
        Set("RowHover", "#E7E4DC");
        Set("RowSelected", "#E4EAF6");
        Set("Danger", "#9F1C14");
        Set("Ok", "#0E7A43");
        Set("FocusRing", "#1E4FCC");
        Set("ScrollTrack", "#F7F6F3");
        Set("ScrollThumb", "#B7B3AA");
        Set("ScrollThumbHover", "#8E8A82");
        Paint("Primary", "#1E4FCC", "#FFFFFF", "#173E9E", "#FFFFFF", "#12307A", "#FFFFFF", "#E6E6EC", "#3A3A44");
        Paint("Secondary", "#FFFFFF", "#1A1A1E", "#E4EAF6", "#1A1A1E", "#D4DEF2", "#1A1A1E", "#E6E6EC", "#3A3A44");
    }

    private static void Paint(string name, string bg, string fg, string hoverBg, string hoverFg, string pressedBg, string pressedFg, string disabledBg, string disabledFg)
    {
        Set(name + "Bg", bg);
        Set(name + "Fg", fg);
        Set(name + "HoverBg", hoverBg);
        Set(name + "HoverFg", hoverFg);
        Set(name + "PressedBg", pressedBg);
        Set(name + "PressedFg", pressedFg);
        Set(name + "DisabledBg", disabledBg);
        Set(name + "DisabledFg", disabledFg);
    }

    private static void Set(string key, string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        System.Windows.Application.Current.Resources[key] = new SolidColorBrush(color);
    }
}
