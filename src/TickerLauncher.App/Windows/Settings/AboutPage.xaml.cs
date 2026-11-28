using System.Diagnostics;
using System.IO;
using System.Windows;
using TickerLauncher.Core.Logging;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

/// <summary>«О программе»: the version, what the program does not do, the log folder and the README. Nothing here is a setting.</summary>
internal partial class AboutPage : UserControl, ISettingsPage
{
    private readonly AppHost _host;

    public AboutPage(AppHost host, SettingsWindow owner)
    {
        _host = host;
        InitializeComponent();
        VersionLine.Text = "Версия " + AppVersion.Display;
        LogFolder.Text = LogLocation.DirectoryPath();
    }

    public void CommitPendingEdits()
    {
    }

    private void OnOpenLogFolder(object sender, RoutedEventArgs e)
    {
        var folder = LogLocation.DirectoryPath();
        try
        {
            Directory.CreateDirectory(folder);
            // The argument list quotes the path, so a user name with a space still opens the right folder.
            Process.Start("explorer.exe", new[] { folder })?.Dispose();
            LogError.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            _host.Log.Error("open log folder: " + ex.Message);
            LogError.Text = "Не удалось открыть папку журнала: " + ex.Message;
            LogError.Visibility = Visibility.Visible;
        }
    }
}
