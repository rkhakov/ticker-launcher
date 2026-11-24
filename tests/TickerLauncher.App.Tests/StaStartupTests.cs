using System.Drawing;
using System.Threading;
using System.Windows.Interop;
using TickerLauncher.App.Tray;
using Xunit;

namespace TickerLauncher.App.Tests;

public class StaStartupTests
{
    [Fact]
    public void Tray_icon_and_hotkey_window_are_created_on_an_sta_thread()
    {
        Exception? error = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                var handles = new List<IntPtr>();
                var icon = TrayIcons.Create(Color.FromArgb(80, 210, 140), handles);
                Assert.True(icon.Width > 0);
                using var source = new HwndSource(new HwndSourceParameters("TickerLauncherStaTest")
                {
                    Width = 1,
                    Height = 1,
                    WindowStyle = unchecked((int)0x80000000)
                });
                Assert.NotEqual(IntPtr.Zero, source.Handle);
                GC.KeepAlive(icon);
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                done.Set();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        Assert.True(done.Wait(TimeSpan.FromSeconds(15)), "STA startup hung before the tray icon and hotkey window were created");
        Assert.Null(error?.ToString());
    }
}
