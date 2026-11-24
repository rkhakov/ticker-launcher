namespace TickerLauncher.Core.Contracts;

public enum SelectionError
{
    None = 0,
    NotFound,
    NotAStock
}

public sealed record SelectionResult(bool Ok, ContractCandidate? Contract, SelectionError Error)
{
    public static SelectionResult Found(ContractCandidate contract) => new(true, contract, SelectionError.None);

    public static SelectionResult Fail(SelectionError error) => new(false, null, error);
}

/// <summary>
/// Keeps only US stocks. Options, warrants, futures and other secTypes are rejected.
/// Several STK/USD hits are resolved deterministically: preferred US primary, then
/// primary name, then the lowest conId.
/// </summary>
public static class StockContractSelector
{
    // NASDAQ before NYSE matches how most active names are listed when both come back.
    private static readonly string[] PreferredPrimaries =
    [
        "NASDAQ",
        "NYSE",
        "ARCA",
        "AMEX",
        "BATS",
        "IEX",
        "ISLAND"
    ];

    public static SelectionResult Select(string requestedSymbol, IReadOnlyList<ContractCandidate> rows)
    {
        var wanted = Compact(Ticker.TickerParser.NormalizeSymbol(requestedSymbol));
        var stocks = new List<ContractCandidate>();
        var sawOtherInstrument = false;

        foreach (var row in rows)
        {
            if (!IsStock(row) || !string.Equals(row.Currency, "USD", StringComparison.OrdinalIgnoreCase))
            {
                if (!IsStock(row))
                    sawOtherInstrument = true;
                continue;
            }

            if (!SymbolMatches(wanted, row))
                continue;

            stocks.Add(row);
        }

        if (stocks.Count == 0)
            return SelectionResult.Fail(rows.Count == 0 || !sawOtherInstrument ? SelectionError.NotFound : SelectionError.NotAStock);

        var best = stocks
            .OrderBy(PrimaryRank)
            .ThenBy(row => (row.PrimaryExchange ?? "").Trim(), StringComparer.Ordinal)
            .ThenBy(row => row.ConId)
            .First();

        return SelectionResult.Found(best);
    }

    public static bool IsStock(ContractCandidate row) =>
        string.Equals(row.SecType?.Trim(), "STK", StringComparison.OrdinalIgnoreCase);

    private static bool SymbolMatches(string compactWanted, ContractCandidate row)
    {
        if (compactWanted.Length == 0)
            return false;
        if (Compact(row.Symbol) == compactWanted)
            return true;
        return Compact(row.LocalSymbol) == compactWanted;
    }

    private static int PrimaryRank(ContractCandidate row)
    {
        var primary = (row.PrimaryExchange ?? "").Trim().ToUpperInvariant();
        var index = Array.IndexOf(PreferredPrimaries, primary);
        return index >= 0 ? index : PreferredPrimaries.Length;
    }

    private static string Compact(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";
        return value.Replace(" ", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal).ToUpperInvariant();
    }
}
