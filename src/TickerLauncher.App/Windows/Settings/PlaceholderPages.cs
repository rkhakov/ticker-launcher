using System.Windows;
using System.Windows.Controls;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows.Settings;

// Placeholders until task 9 builds the real sections. It deletes the classes here
// (the new UpdatesPage.xaml etc. would not compile next to them) and then the file.
// The window keeps creating them with `new XxxPage(host, this)`.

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
