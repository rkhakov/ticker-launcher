using System.Windows;
using System.Windows.Controls;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

// Placeholders until tasks 7-9 build the real sections. Each task deletes its class here
// (the new GeneralPage.xaml etc. would not compile next to it); task 9 deletes the file.
// The window keeps creating them with `new XxxPage(host, this)`.

internal sealed class GeneralPage : PlaceholderPage
{
    public GeneralPage(AppHost host, SettingsWindow owner) : base("Основное") { }
}

internal sealed class ConnectionPage : PlaceholderPage
{
    public ConnectionPage(AppHost host, SettingsWindow owner) : base("Подключение") { }
}

internal sealed class UpdatesPage : PlaceholderPage
{
    public UpdatesPage(AppHost host, SettingsWindow owner) : base("Обновления") { }
}

internal sealed class AboutPage : PlaceholderPage
{
    public AboutPage(AppHost host, SettingsWindow owner) : base("О программе") { }
}

internal abstract class PlaceholderPage : UserControl, ISettingsPage
{
    protected PlaceholderPage(string title)
    {
        Content = new TextBlock
        {
            Text = title,
            FontSize = 20,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(24, 12, 24, 0)
        };
    }

    public void CommitPendingEdits()
    {
    }
}
