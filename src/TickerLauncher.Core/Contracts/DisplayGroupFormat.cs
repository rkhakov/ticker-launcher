using System.Globalization;

namespace TickerLauncher.Core.Contracts;

/// <summary>
/// Official display-group contract string. EClient.updateDisplayGroup documents
/// "contractID@exchange", for example "8314@SMART".
/// </summary>
public static class DisplayGroupFormat
{
    public static string ForSmart(int conId)
    {
        if (conId <= 0)
            throw new ArgumentOutOfRangeException(nameof(conId));
        return conId.ToString(CultureInfo.InvariantCulture) + "@SMART";
    }
}
