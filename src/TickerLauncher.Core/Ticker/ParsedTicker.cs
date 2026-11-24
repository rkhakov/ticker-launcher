namespace TickerLauncher.Core.Ticker;

public enum TickerError
{
    None = 0,
    Empty,
    Invalid,
    InvalidGroup
}

public sealed record ParsedTicker(string Symbol, int DisplayGroup, bool GroupSpecified);
