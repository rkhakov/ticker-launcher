using TickerLauncher.App.Theme;
using Xunit;

namespace TickerLauncher.App.Tests;

public class ThemeTests
{
    [Theory]
    [InlineData("light", true, true)] [InlineData("light", false, true)]
    [InlineData("dark", false, false)] [InlineData("dark", true, false)]
    [InlineData("system", false, true)] [InlineData("system", true, false)] [InlineData(null, true, false)]
    public void Resolves_theme(string? theme, bool systemIsDark, bool expectedLight) =>
        Assert.Equal(expectedLight, ThemeManager.Resolve(theme, systemIsDark));
}
