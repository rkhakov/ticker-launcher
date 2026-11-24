using System.Windows;
using System.Windows.Media;

namespace TickerLauncher.App.Theme;

public static class ThemeManager
{
    public static void Apply(string? theme)
    {
        var light = string.Equals(theme, "light", StringComparison.OrdinalIgnoreCase);
        Set("Card", light ? "#F7F4EE" : "#141418");
        Set("CardBorder", light ? "#E4DED3" : "#3A3A44");
        Set("Text", light ? "#1C1B19" : "#F4F4F6");
        Set("Muted", light ? "#6F6A62" : "#9B9BA6");
        Set("Accent", light ? "#2C5C9E" : "#9EBBFF");
        Set("Input", light ? "#FFFFFF" : "#1B1B21");
        Set("Row", light ? "#EFEAE2" : "#22222A");
        Set("RowSelected", light ? "#E2E8F6" : "#31384C");
        Set("Danger", light ? "#B42318" : "#FF8D7E");
        Set("Ok", light ? "#0E7A43" : "#7DDBA3");
    }

    private static void Set(string key, string hex)
    {
        var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex);
        System.Windows.Application.Current.Resources[key] = new SolidColorBrush(color);
    }
}
