using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using TickerLauncher.App.Tray;
using TickerLauncher.App.Windows;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Ib;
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

    [Fact]
    public void Launcher_and_settings_windows_can_be_shown_on_an_sta_thread()
    {
        Exception? error = null;
        var done = new ManualResetEventSlim(false);
        var thread = new Thread(() =>
        {
            try
            {
                var app = new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                var dir = Path.Combine(Path.GetTempPath(), "tl-sta-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var host = new AppHost(
                    new AppSettings(),
                    new JsonSettingsStore(Path.Combine(dir, "settings.json")),
                    new TickerHistory(10),
                    new RollingFileLog(Path.Combine(dir, "log.txt")),
                    new TwConnection(new TwConnectionOptions { Port = 1, ConnectTimeout = TimeSpan.FromMilliseconds(200) }),
                    new TickerLauncher.App.Native.GlobalHotkey());
                var launcher = new LauncherWindow(host);
                launcher.Show();
                if (!launcher.IsVisible || launcher.ActualWidth < 50)
                    throw new InvalidOperationException("launcher window was not shown");
                var settings = new SettingsWindow(host);
                settings.Show();
                if (!settings.IsVisible)
                    throw new InvalidOperationException("settings window was not shown");
                settings.Close();
                launcher.Close();
                GC.KeepAlive(app);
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
        Assert.True(done.Wait(TimeSpan.FromSeconds(20)), "STA window construction hung");
        Assert.Null(error?.ToString());
    }
}
