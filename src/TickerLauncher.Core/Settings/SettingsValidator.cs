using TickerLauncher.Core.Updates;

namespace TickerLauncher.Core.Settings;

public static class SettingsValidator
{
    public static AppSettings Normalize(AppSettings? settings)
    {
        var source = settings ?? new AppSettings();
        var normalized = source.Clone();

        if (normalized.DisplayGroup is < 1 or > 7)
            normalized.DisplayGroup = 1;

        if (string.IsNullOrWhiteSpace(normalized.Host))
            normalized.Host = "127.0.0.1";
        else
            normalized.Host = normalized.Host.Trim();

        if (normalized.Port is < 1 or > 65535)
            normalized.Port = 7497;

        if (normalized.ClientId is < 0 or > 999999)
            normalized.ClientId = 77;

        if (normalized.HistorySize is < 1 or > 200)
            normalized.HistorySize = 30;

        normalized.Theme = (normalized.Theme ?? "").Trim().ToLowerInvariant() switch
        {
            "light" => "light",
            "dark" => "dark",
            _ => "system"
        };
        normalized.UpdateUrl = string.IsNullOrWhiteSpace(source.UpdateUrl) ? "" : source.UpdateUrl.Trim().TrimEnd('/');
        if (!UpdateFeed.IsAcceptableFeed(normalized.UpdateUrl))
            normalized.UpdateUrl = "";
        normalized.UpdateToken = UpdateFeed.NormalizeToken(source.UpdateToken);
        normalized.UpdateTokenProtected = UpdateFeed.NormalizeProtected(source.UpdateTokenProtected);

        if (!Hotkey.HotkeyParser.TryParse(normalized.Hotkey, out var chord, out _))
            normalized.Hotkey = "Ctrl+Space";
        else
            normalized.Hotkey = Hotkey.HotkeyParser.Format(chord);

        return normalized;
    }

    public static IReadOnlyList<string> Problems(AppSettings settings)
    {
        var problems = new List<string>();
        if (settings.DisplayGroup is < 1 or > 7)
            problems.Add("group");
        if (string.IsNullOrWhiteSpace(settings.Host))
            problems.Add("host");
        if (settings.Port is < 1 or > 65535)
            problems.Add("port");
        if (settings.ClientId is < 0 or > 999999)
            problems.Add("clientId");
        if (settings.HistorySize is < 1 or > 200)
            problems.Add("history");
        if (!Hotkey.HotkeyParser.TryParse(settings.Hotkey, out _, out _))
            problems.Add("hotkey");
        if (!string.Equals(settings.Theme, "dark", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(settings.Theme, "light", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(settings.Theme, "system", StringComparison.OrdinalIgnoreCase))
            problems.Add("theme");
        if (!UpdateFeed.IsAcceptableFeed(settings.UpdateUrl))
            problems.Add("updateUrl");
        if (!string.IsNullOrWhiteSpace(settings.UpdateToken) && UpdateFeed.NormalizeToken(settings.UpdateToken) == null)
            problems.Add("updateToken");
        return problems;
    }
}
