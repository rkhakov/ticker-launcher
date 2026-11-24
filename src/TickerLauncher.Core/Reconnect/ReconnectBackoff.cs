namespace TickerLauncher.Core.Reconnect;

public static class ReconnectBackoff
{
    public static TimeSpan Delay(int attempt, bool clientIdInUse)
    {
        if (clientIdInUse)
            return TimeSpan.FromSeconds(10);

        if (attempt < 0)
            attempt = 0;

        var seconds = 1 << Math.Min(attempt, 3);
        return TimeSpan.FromSeconds(Math.Min(8, seconds));
    }
}
