namespace TickerLauncher.Core.Contracts;

public sealed record ContractCandidate(
    int ConId,
    string Symbol,
    string SecType,
    string Currency,
    string Exchange,
    string PrimaryExchange,
    string LocalSymbol,
    string LongName);
