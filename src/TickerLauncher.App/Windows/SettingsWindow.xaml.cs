using System.ComponentModel;
using System.Windows;
using System.Windows.Shapes;
using System.Windows.Threading;
using TickerLauncher.App.Windows.Settings;
using TickerLauncher.Core.Text;
using Wpf.Ui.Abstractions;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;
using LinkState = TickerLauncher.Ib.LinkState;
using UserControl = System.Windows.Controls.UserControl;

namespace TickerLauncher.App.Windows;

/// <summary>
/// Settings with a section menu. Every change is applied at once by its section
/// (AppHost.Update), so there is no Save button. Sections are created once and kept,
/// so reopening the window never loses what is being typed.
/// </summary>
public partial class SettingsWindow : FluentWindow
{
    private readonly AppHost _host;
    private readonly Dictionary<SettingsPage, UserControl> _sections = new();
    private readonly Dictionary<SettingsPage, NavigationViewItem> _items = new();
    private readonly DispatcherTimer _savedTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    public SettingsWindow(AppHost host)
    {
        _host = host;
        InitializeComponent();
        Add(SettingsPage.General, GeneralItem, new GeneralPage(host, this));
        Add(SettingsPage.Connection, ConnectionItem, new ConnectionPage(host, this));
        Add(SettingsPage.Updates, UpdatesItem, new UpdatesPage(host, this));
        Add(SettingsPage.About, AboutItem, new AboutPage(host, this));
        Navigation.SetPageProviderService(new ReadySections(_sections.Values));
        Navigation.SelectionChanged += OnSelectionChanged;
        Navigation.Loaded += (_, _) => Navigate(CurrentPage);

        _savedTimer.Tick += (_, _) =>
        {
            _savedTimer.Stop();
            SavedNote.Visibility = Visibility.Collapsed;
        };
        host.Connection.StateChanged += OnLinkChanged;
        ApplicationThemeManager.Changed += OnThemeChanged;
        Closed += (_, _) =>
        {
            _savedTimer.Stop();
            host.Connection.StateChanged -= OnLinkChanged;
            ApplicationThemeManager.Changed -= OnThemeChanged;
        };
        RefreshStatus();
    }

    public SettingsPage CurrentPage { get; private set; } = SettingsPage.General;

    public void ShowPage(SettingsPage page)
    {
        CurrentPage = page;
        // Before the menu is loaded there is no frame to navigate yet; Loaded opens CurrentPage.
        if (Navigation.IsLoaded)
            Navigate(page);
    }

    /// <summary>Brings the open window forward without reloading anything in it.</summary>
    public void Reactivate()
    {
        if (!IsVisible)
            Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    /// <summary>Shows the outcome of a change: a quiet "Сохранено" for two seconds, or the problem until it is closed.</summary>
    public void Report(SettingsApplyResult result)
    {
        _savedTimer.Stop();
        if (result.Saved && string.IsNullOrEmpty(result.Warning))
        {
            Problem.IsOpen = false;
            SavedNote.Visibility = Visibility.Visible;
            _savedTimer.Start();
            return;
        }

        SavedNote.Visibility = Visibility.Collapsed;
        Problem.Severity = result.Saved ? InfoBarSeverity.Warning : InfoBarSeverity.Error;
        Problem.Title = result.Saved ? "Сохранено, но не всё применилось" : "Не сохранено";
        Problem.Message = result.Warning;
        Problem.IsOpen = true;
    }

    internal UserControl Section(SettingsPage page) => _sections[page];

    protected override void OnClosing(CancelEventArgs e)
    {
        foreach (var section in _sections.Values.OfType<ISettingsPage>())
        {
            try
            {
                section.CommitPendingEdits();
            }
            catch (Exception ex)
            {
                _host.Log.Error("settings commit: " + ex);
            }
        }

        base.OnClosing(e);
    }

    private void Add<TSection>(SettingsPage page, NavigationViewItem item, TSection section) where TSection : UserControl, ISettingsPage
    {
        _sections.Add(page, section);
        _items.Add(page, item);
        item.TargetPageType = section.GetType();
        // NavigationView shows sections in a Frame, and a Frame does not pass the window's text
        // colour and font down to its content.
        section.SetResourceReference(ForegroundProperty, "TextFillColorPrimaryBrush");
        section.SetResourceReference(FontFamilyProperty, "UiFont");
    }

    private void Navigate(SettingsPage page) => Navigation.Navigate(_items[page].TargetPageTag, null);

    private void OnSelectionChanged(NavigationView sender, RoutedEventArgs args)
    {
        foreach (var (page, item) in _items)
        {
            if (ReferenceEquals(sender.SelectedItem, item))
                CurrentPage = page;
        }
    }

    private void OnLinkChanged(LinkState _) => Dispatcher.BeginInvoke(RefreshStatus);

    private void RefreshStatus()
    {
        var state = _host.Connection.State;
        StatusText.Text = ConnectionText.TitlePill(state == LinkState.Connected, state == LinkState.Connecting, _host.Settings.Port);
        var color = state switch
        {
            LinkState.Connected => "AppSuccess",
            LinkState.Connecting => "AppWarning",
            _ => "AppDanger"
        };
        StatusDot.SetResourceReference(Shape.FillProperty, color);
        StatusTint.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, color);
    }

    // WPF-UI re-tints only the main window (the ticker popup) when the theme changes.
    // Without this, Mica and the frame of this window would stay in the old theme.
    // A window not shown yet gets the current theme from FluentWindow when it is shown.
    private void OnThemeChanged(ApplicationTheme theme, System.Windows.Media.Color accent)
    {
        if (new System.Windows.Interop.WindowInteropHelper(this).Handle != IntPtr.Zero)
            WindowBackgroundManager.UpdateBackground(this, theme, WindowBackdropType);
    }

    /// <summary>NavigationView asks for a section by its type; it gets the one instance made by the window.</summary>
    private sealed class ReadySections(IEnumerable<UserControl> sections) : INavigationViewPageProvider
    {
        public object? GetPage(Type pageType) => sections.FirstOrDefault(section => section.GetType() == pageType);
    }
}
