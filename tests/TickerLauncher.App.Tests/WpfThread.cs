using System.Collections.Concurrent;
using System.Runtime.ExceptionServices;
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
            {
                // An exception that escaped here would end the thread and every later test would hang.
                try
                {
                    work();
                }
                catch (Exception)
                {
                }
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
    }

    /// <summary>Runs the action on the STA thread. False if it did not finish in time; an exception it throws is rethrown here.</summary>
    public static bool Run(Action action, TimeSpan timeout)
    {
        var done = new ManualResetEventSlim(false);
        ExceptionDispatchInfo? error = null;
        Queue.Add(() =>
        {
            try { action(); }
            catch (Exception ex) { error = ExceptionDispatchInfo.Capture(ex); }
            finally { done.Set(); }
        });
        if (!done.Wait(timeout))
            return false;
        error?.Throw();
        return true;
    }
}
