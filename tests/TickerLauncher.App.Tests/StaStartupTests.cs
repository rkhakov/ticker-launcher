using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using TickerLauncher.App.Theme;
using TickerLauncher.App.Tray;
using TickerLauncher.App.Windows;
using TickerLauncher.App.Windows.Settings;
using TickerLauncher.Core.History;
using TickerLauncher.Core.Logging;
using TickerLauncher.Core.Settings;
using TickerLauncher.Ib;
using Xunit;

namespace TickerLauncher.App.Tests;

[Collection("Wpf")]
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
                using var source = TrayIcons.LoadAppIcon();
                var icon = TrayIcons.WithStatus(source, Color.FromArgb(80, 210, 140), handles);
                Assert.True(icon.Width is 16 or 32);
                using var hotkey = new HwndSource(new HwndSourceParameters("TickerLauncherStaTest")
                {
                    Width = 1,
                    Height = 1,
                    WindowStyle = unchecked((int)0x80000000)
                });
                Assert.NotEqual(IntPtr.Zero, hotkey.Handle);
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
        Assert.True(WpfThread.Run(() =>
        {
            try
            {
                var app = System.Windows.Application.Current ?? new System.Windows.Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                ThemeManager.EnsureResources(app);

                var dir = Path.Combine(Path.GetTempPath(), "tl-sta-" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                var shots = Environment.GetEnvironmentVariable("TL_SCREENSHOT_DIR");
                if (string.IsNullOrWhiteSpace(shots))
                    shots = Path.Combine(dir, "ui");
                Directory.CreateDirectory(shots);
                var host = new AppHost(
                    new AppSettings(),
                    new JsonSettingsStore(Path.Combine(dir, "settings.json")),
                    new TickerHistory(10),
                    new RollingFileLog(Path.Combine(dir, "log.txt")),
                    new TwConnection(new TwConnectionOptions { Port = 1, ConnectTimeout = TimeSpan.FromMilliseconds(200) }),
                    new TickerLauncher.App.Native.GlobalHotkey());
                host.History.Remember("AAPL", "Apple Inc.", "NASDAQ");
                host.History.Remember("AMD");
                ThemeManager.Apply("dark");
                var launcher = new LauncherWindow(host);
                launcher.Show();
                if (!launcher.IsVisible || launcher.ActualWidth < 50)
                    throw new InvalidOperationException("launcher window was not shown");
                var settings = new SettingsWindow(host);
                settings.Show();
                if (!settings.IsVisible)
                    throw new InvalidOperationException("settings window was not shown");
                SaveTray(shots);
                Capture(settings, launcher, shots, "dark");
                ThemeManager.Apply("light");
                Capture(settings, launcher, shots, "light");
                foreach (var name in new[] { "settings-dark.png", "settings-dark-hover.png", "popup-dark.png", "settings-light.png", "settings-light-hover.png", "popup-light.png" })
                {
                    var file = new FileInfo(Path.Combine(shots, name));
                    if (!file.Exists || file.Length < 8000)
                        throw new InvalidOperationException("screenshot missing or empty: " + file.FullName);
                }

                var trayShot = new FileInfo(Path.Combine(shots, "tray-icon.png"));
                if (!trayShot.Exists || trayShot.Length < 80)
                    throw new InvalidOperationException("tray icon screenshot missing: " + trayShot.FullName);

                settings.Close();
                launcher.Close();
                GC.KeepAlive(app);
            }
            catch (Exception ex)
            {
                error = ex;
            }
        }, TimeSpan.FromSeconds(45)), "STA window construction hung");
        Assert.Null(error?.ToString());
    }

    private static void SaveTray(string directory)
    {
        var handles = new List<IntPtr>();
        using var source = TrayIcons.LoadAppIcon();
        var icon = TrayIcons.WithStatus(source, Color.FromArgb(80, 210, 140), handles);
        using var bitmap = icon.ToBitmap();
        bitmap.Save(Path.Combine(directory, "tray-icon.png"), System.Drawing.Imaging.ImageFormat.Png);
        foreach (var handle in handles)
            TrayIcons.Destroy(handle);
    }

    private static void Capture(SettingsWindow settings, LauncherWindow launcher, string directory, string theme)
    {
        settings.ShowPage(SettingsPage.General);
        SettingsWindowTests.WaitForSection(settings, SettingsPage.General);
        Save(settings, Path.Combine(directory, "settings-" + theme + ".png"));
        settings.ShowPage(SettingsPage.Connection);
        SettingsWindowTests.WaitForSection(settings, SettingsPage.Connection);
        // The hover look of a WPF-UI button: its template paints MouseOverBackground while the pointer is over it.
        var button = FindButton(settings, "Проверить соединение");
        button.Background = button.MouseOverBackground;
        button.BorderBrush = button.MouseOverBorderBrush;
        settings.UpdateLayout();
        Save(settings, Path.Combine(directory, "settings-" + theme + "-hover.png"));
        var input = (System.Windows.Controls.TextBox)launcher.FindName("Input");
        // Same state for both themes: "A" typed, then one ↓ highlights the first row.
        input.Text = "";
        input.Text = "A";
        PressKey(input, System.Windows.Input.Key.Down);
        launcher.UpdateLayout();
        var name = FindVisibleText(launcher, "Apple Inc.");
        var footer = FindVisibleText(launcher, "Нет соединения с TWS");
        if (footer.TranslatePoint(new System.Windows.Point(), launcher).Y <= name.TranslatePoint(new System.Windows.Point(), launcher).Y)
            throw new InvalidOperationException("connection status is not below the suggestions");
        Save(launcher, Path.Combine(directory, "popup-" + theme + ".png"));
    }

    private static void PressKey(System.Windows.Controls.TextBox target, System.Windows.Input.Key key)
    {
        var source = PresentationSource.FromVisual(target) ?? throw new InvalidOperationException("input has no presentation source");
        target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key)
        {
            RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent
        });
    }

    private static System.Windows.Controls.TextBlock FindVisibleText(DependencyObject root, string text)
    {
        var found = FindTextOrNull(root, text);
        if (found == null || !found.IsVisible)
            throw new InvalidOperationException("visible text not found: " + text);
        return found;
    }

    internal static System.Windows.Controls.TextBlock? FindTextOrNull(DependencyObject root, string text)
    {
        if (root is System.Windows.Controls.TextBlock block && block.Text == text)
            return block;
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var found = FindTextOrNull(System.Windows.Media.VisualTreeHelper.GetChild(root, index), text);
            if (found != null)
                return found;
        }

        return null;
    }

    private static Wpf.Ui.Controls.Button FindButton(DependencyObject root, string content) =>
        FindButtonOrNull(root, content) ?? throw new InvalidOperationException("button not found: " + content);

    private static Wpf.Ui.Controls.Button? FindButtonOrNull(DependencyObject root, string content)
    {
        if (root is Wpf.Ui.Controls.Button button && button.Content as string == content)
            return button;
        for (var index = 0; index < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); index++)
        {
            var found = FindButtonOrNull(System.Windows.Media.VisualTreeHelper.GetChild(root, index), content);
            if (found != null)
                return found;
        }

        return null;
    }

    private static void Save(Window window, string path)
    {
        window.UpdateLayout();
        if (window.ActualWidth < 10 || window.ActualHeight < 10)
        {
            window.Measure(new System.Windows.Size(720, 800));
            window.Arrange(new Rect(0, 0, 720, 800));
            window.UpdateLayout();
        }

        var width = Math.Max(1, (int)Math.Ceiling(window.ActualWidth));
        var height = Math.Max(1, (int)Math.Ceiling(window.ActualHeight));
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        if (window is Wpf.Ui.Controls.FluentWindow)
        {
            // Mica is drawn by DWM and never reaches RenderTargetBitmap. Put the solid fallback
            // (what Windows 10 shows) under the window so the picture is not see-through.
            var backdrop = new System.Windows.Media.DrawingVisual();
            using (var context = backdrop.RenderOpen())
                context.DrawRectangle((System.Windows.Media.Brush)System.Windows.Application.Current.Resources["ApplicationBackgroundBrush"], null, new Rect(0, 0, width, height));
            bitmap.Render(backdrop);
        }

        bitmap.Render(window);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
