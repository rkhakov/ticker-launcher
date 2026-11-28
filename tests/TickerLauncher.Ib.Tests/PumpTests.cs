using IBApi;
using Xunit;

namespace TickerLauncher.Ib.Tests;

public class PumpTests
{
    [Fact]
    public async Task A_callback_that_throws_leaves_the_pump_signalled_for_the_messages_queued_after_it()
    {
        // EReader.processMsgs stops at the message whose callback threw. The messages queued after it
        // must be decoded now, not when TWS happens to send the next one.
        var signal = new EReaderMonitorSignal();
        Exception? reported = null;

        TwConnection.Drain(() => throw new InvalidOperationException("callback"), signal, ex => reported = ex);

        var woke = Task.Run(signal.waitForSignal);
        var first = await Task.WhenAny(woke, Task.Delay(TimeSpan.FromSeconds(2)));
        signal.issueSignal(); // frees the waiting thread when the test fails

        Assert.True(first == woke, "the pump waits for the next message from TWS");
        Assert.IsType<InvalidOperationException>(reported);
    }

    [Fact]
    public void A_fault_handler_that_throws_does_not_take_the_pump_down()
    {
        var signal = new EReaderMonitorSignal();

        TwConnection.Drain(() => throw new InvalidOperationException("callback"), signal, _ => throw new IOException("log"));
    }
}
