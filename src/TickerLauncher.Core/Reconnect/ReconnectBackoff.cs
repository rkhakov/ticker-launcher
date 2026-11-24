namespace TickerLauncher.Core.Reconnect;

public static class ReconnectBackoff
{
    public static TimeSpan Delay(int attempt, bool clientIdInUse)
    {
        if (clientIdInUse)
            return TimeSpan.FromSeconds(15);

        if (attempt < 0)
            attempt = 0;

        if (attempt >= 5)
            return TimeSpan.FromSeconds(30);

        return TimeSpan.FromSeconds(1 << attempt);
    }
}
