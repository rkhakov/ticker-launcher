namespace TickerLauncher.App.Windows.Settings;

/// <summary>The sections of the settings window, in menu order.</summary>
public enum SettingsPage
{
    General,
    Connection,
    Updates,
    About
}

/// <summary>A settings section. Each one is a UserControl with the constructor (AppHost host, SettingsWindow owner).</summary>
public interface ISettingsPage
{
    /// <summary>Applies a value that is still being typed (focus never left the field). Called when the window closes.</summary>
    void CommitPendingEdits();
}
