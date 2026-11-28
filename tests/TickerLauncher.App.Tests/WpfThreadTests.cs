using Xunit;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
public class WpfThreadTests
{
    [Fact]
    public void An_exception_in_queued_work_reaches_the_caller_and_the_thread_keeps_running()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            WpfThread.Run(() => throw new InvalidOperationException("stray"), TimeSpan.FromSeconds(10)));
        Assert.Equal("stray", error.Message);

        var ran = false;
        Assert.True(WpfThread.Run(() => ran = true, TimeSpan.FromSeconds(10)), "the shared STA thread stopped after an exception");
        Assert.True(ran);
    }
}
