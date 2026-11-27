using System.Windows;
using System.Windows.Input;

namespace TickerLauncher.App.Windows.Settings;

internal static class FieldFocus
{
    /// <summary>
    /// Whether keyboard focus left the field for another element of the same window (Tab, a click),
    /// which confirms what was typed. WPF also raises LostKeyboardFocus when the window loses
    /// activation while the field keeps logical focus: Alt+Tab to TWS or a TWS dialog (no new focus)
    /// or the ticker popup (focus in another window). A half-typed value is not confirmed then.
    /// </summary>
    public static bool MovedWithinWindow(DependencyObject field, KeyboardFocusChangedEventArgs e) =>
        e.NewFocus is DependencyObject target
        && PresentationSource.FromDependencyObject(field) is { } window
        && ReferenceEquals(window, PresentationSource.FromDependencyObject(target));
}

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
