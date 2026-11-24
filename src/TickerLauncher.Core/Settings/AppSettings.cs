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

    public string Theme { get; set; } = "dark";

    /// <summary>
    /// Empty means the public releases repository. A personal access token for a
    /// private feed lives only in this file on the machine, never in the exe.
    /// </summary>
    public string UpdateUrl { get; set; } = "";

    public string UpdateToken { get; set; } = "";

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
        UpdateToken = UpdateToken
    };
}
