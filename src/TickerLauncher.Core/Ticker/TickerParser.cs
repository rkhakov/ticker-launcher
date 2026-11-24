using System.Globalization;
using System.Text.RegularExpressions;

namespace TickerLauncher.Core.Ticker;

/// <summary>
/// Normalizes a launcher line. A leading 1-7 and a space or colon selects
/// a display group ("2 AAPL", "2:MSFT"). Class shares use the IB symbol
/// with a space ("BRK.B" becomes "BRK B").
/// </summary>
public static partial class TickerParser
{
    [GeneratedRegex(@"^([0-9]+)(?:\s+|:)(.+)$", RegexOptions.CultureInvariant)]
    private static partial Regex GroupPrefix();

    [GeneratedRegex(@"^[A-Z][A-Z0-9]{0,4}(?: [A-Z])?$", RegexOptions.CultureInvariant)]
    private static partial Regex SymbolPattern();

    [GeneratedRegex(@"^([A-Z]{1,5})\.([A-Z])$", RegexOptions.CultureInvariant)]
    private static partial Regex ClassDot();

    public static bool TryParse(string? raw, int defaultGroup, out ParsedTicker parsed, out TickerError error)
    {
        parsed = new ParsedTicker("", defaultGroup, false);
        if (string.IsNullOrWhiteSpace(raw))
        {
            error = TickerError.Empty;
            return false;
        }

        if (defaultGroup is < 1 or > 7)
        {
            error = TickerError.InvalidGroup;
            return false;
        }

        var text = raw.Trim().ToUpper(CultureInfo.InvariantCulture);
        text = CollapseWhitespace(text);

        var group = defaultGroup;
        var specified = false;
        var match = GroupPrefix().Match(text);
        if (match.Success)
        {
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedGroup)
                || parsedGroup is < 1 or > 7)
            {
                error = TickerError.InvalidGroup;
                return false;
            }

            group = parsedGroup;
            specified = true;
            text = match.Groups[2].Value.Trim();
        }

        text = NormalizeSymbol(text);
        if (!SymbolPattern().IsMatch(text))
        {
            error = TickerError.Invalid;
            return false;
        }

        parsed = new ParsedTicker(text, group, specified);
        error = TickerError.None;
        return true;
    }

    public static string NormalizeSymbol(string text)
    {
        text = CollapseWhitespace(text.Trim().ToUpper(CultureInfo.InvariantCulture));
        var dotted = ClassDot().Match(text);
        if (dotted.Success)
            return dotted.Groups[1].Value + " " + dotted.Groups[2].Value;
        return text;
    }

    /// <summary>
    /// The part of the line used for history matching, without a group prefix.
    /// </summary>
    public static string SymbolPrefix(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        var text = CollapseWhitespace(raw.Trim().ToUpper(CultureInfo.InvariantCulture));
        var match = GroupPrefix().Match(text);
        if (match.Success && int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var group) && group is >= 1 and <= 7)
            text = match.Groups[2].Value.Trim();

        return text;
    }

    /// <summary>
    /// Group shown while the line is still incomplete. "2 " is group 2
    /// even before the symbol is valid.
    /// </summary>
    public static int PeekGroup(string? raw, int defaultGroup)
    {
        if (defaultGroup is < 1 or > 7)
            defaultGroup = 1;
        if (string.IsNullOrWhiteSpace(raw))
            return defaultGroup;

        var text = raw.TrimStart().ToUpper(CultureInfo.InvariantCulture);
        var match = GroupPeek().Match(text);
        return match.Success ? int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture) : defaultGroup;
    }

    [GeneratedRegex(@"^([1-7])(?:\s|:|$)", RegexOptions.CultureInvariant)]
    private static partial Regex GroupPeek();

    public static string WithGroupPrefix(int? group, bool specified, string symbol)
    {
        if (specified && group is >= 1 and <= 7)
            return group.Value.ToString(CultureInfo.InvariantCulture) + " " + symbol;
        return symbol;
    }

    private static string CollapseWhitespace(string text)
    {
        var parts = text.Split((char[])[' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }
}
