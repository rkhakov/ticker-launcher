using System.Text.Json.Serialization;

namespace TickerLauncher.Core.Settings;

public sealed class AppSettings
{
    public int DisplayGroup { get; set; } = 1;

    public string Hotkey { get; set; } = "Ctrl+Space";

    public string Host { get; set; } = "127.0.0.1";

    public int Port { get; set; } = 7497;

    public int ClientId { get; set; } = 77;

    public bool Autostart { get; set; }

    public int HistorySize { get; set; } = 30;

    public string Theme { get; set; } = "system";

    /// <summary>Empty means the private repository https://github.com/rkhakov/ticker-launcher.</summary>
    public string UpdateUrl { get; set; } = "";

    /// <summary>DPAPI blob, base64. Never a plaintext token.</summary>
    public string UpdateTokenProtected { get; set; } = "";

    /// <summary>Legacy plaintext from an older build. Migrated once, then omitted.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? UpdateToken { get; set; }

    public AppSettings Clone() => new()
    {
        DisplayGroup = DisplayGroup,
        Hotkey = Hotkey,
        Host = Host,
        Port = Port,
        ClientId = ClientId,
        Autostart = Autostart,
        HistorySize = HistorySize,
        Theme = Theme,
        UpdateUrl = UpdateUrl,
        UpdateTokenProtected = UpdateTokenProtected,
        UpdateToken = UpdateToken
    };
}
