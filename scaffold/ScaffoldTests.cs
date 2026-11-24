using Xunit;

namespace TickerLauncher.Scaffold;

public class ScaffoldTests
{
    [Fact]
    public void Repository_builds_on_dotnet_8()
    {
        Assert.Equal(8, Environment.Version.Major);
    }
}
