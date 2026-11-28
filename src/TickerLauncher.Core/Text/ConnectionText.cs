namespace TickerLauncher.Core.Text;

public static class ConnectionText
{
    public static string Account(int port) => port switch
    {
        7497 => "paper",
        7496 => "live",
        _ => $"порт {port}"
    };

    public static string Footer(bool connected, bool connecting, int port)
    {
        if (connected)
            return $"TWS подключена · {Account(port)}";

        return connecting ? "Подключение к TWS…" : "Нет соединения с TWS";
    }

    public static string TitlePill(bool connected, bool connecting, int port)
    {
        if (connected)
            return port is 7497 or 7496
                ? $"Подключено · {Account(port)} {port}"
                : $"Подключено · {Account(port)}";

        return connecting ? "Подключение…" : "Нет соединения";
    }
}
