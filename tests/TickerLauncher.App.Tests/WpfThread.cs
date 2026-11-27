using System.Collections.Concurrent;
using System.Threading;

namespace TickerLauncher.App.Tests;

/// <summary>One long-lived STA thread for every test that touches System.Windows.Application (it is thread-affine).</summary>
internal static class WpfThread
{
    private static readonly BlockingCollection<Action> Queue = new();

    static WpfThread()
    {
        var thread = new Thread(() =>
        {
            foreach (var work in Queue.GetConsumingEnumerable())
                work();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    public static bool Run(Action action, TimeSpan timeout)
    {
        var done = new ManualResetEventSlim(false);
        Queue.Add(() =>
        {
            try { action(); }
            finally { done.Set(); }
        });
        return done.Wait(timeout);
    }
}
