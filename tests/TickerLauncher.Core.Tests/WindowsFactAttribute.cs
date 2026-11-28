using Xunit;

namespace TickerLauncher.Core.Tests;

/// <summary>
/// A test that relies on Windows file behaviour: locking (a file another handle holds open without
/// sharing cannot be renamed, replaced or read) or access rules (ACLs). Other systems differ, so it is skipped.
/// </summary>
public sealed class WindowsFactAttribute : FactAttribute
{
    public WindowsFactAttribute()
    {
        if (!OperatingSystem.IsWindows())
            Skip = "Windows file locking and access rules";
    }
}
