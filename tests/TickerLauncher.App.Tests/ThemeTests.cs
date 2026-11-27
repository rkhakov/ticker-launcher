using TickerLauncher.App.Theme;
using Xunit;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
public class ThemeTests
{
    [Theory]
    [InlineData("light", true, true)] [InlineData("light", false, true)]
    [InlineData("dark", false, false)] [InlineData("dark", true, false)]
    [InlineData("system", false, true)] [InlineData("system", true, false)] [InlineData(null, true, false)]
    public void Resolves_theme(string? theme, bool systemIsDark, bool expectedLight) =>
        Assert.Equal(expectedLight, ThemeManager.Resolve(theme, systemIsDark));

    [Fact]
    public void System_theme_change_reapplies_only_when_theme_is_system()
    {
        Exception? error = null;
        Assert.True(WpfThread.Run(() =>
        {
            var original = ThemeManager.SystemIsDark;
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);
                var systemDark = true;
                ThemeManager.SystemIsDark = () => systemDark;

                ThemeManager.Apply("dark");
                systemDark = false;
                ThemeManager.ReapplyIfSystem();
                Assert.False(ThemeManager.AppliedLight);

                systemDark = true;
                ThemeManager.Apply("system");
                Assert.False(ThemeManager.AppliedLight);
                systemDark = false;
                ThemeManager.ReapplyIfSystem();
                Assert.True(ThemeManager.AppliedLight);

                ThemeManager.Apply("system");
                ThemeManager.Apply("system");
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                ThemeManager.SystemIsDark = original;
            }
        }, TimeSpan.FromSeconds(30)));
        Assert.Null(error?.ToString());
    }
}
