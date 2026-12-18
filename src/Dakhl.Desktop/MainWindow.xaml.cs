using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Desktop.Views;
using Dakhl.Domain;

namespace Dakhl.Desktop;

public partial class MainWindow : Window
{
    private static readonly string[] ShortcutPages =
    {
        "dashboard", "invoices", "products", "parties", "cheques",
        "installments", "treasury", "transactions", "accounting"
    };

    private bool _ready;
    private bool _navSyncing;
    private bool _exitSyncStarted;
    private bool _exitSyncFinished;
    private string _currentPage = "welcome";
    private string _activeGroup = string.Empty;
    private readonly ObservableCollection<ShellTab> _tabItems = new();
    private ShellTab? ActiveTab => _tabItems.FirstOrDefault(tab => tab.IsActive);
    private ReminderSummary? _reminders;
    private ReminderToastWindow? _reminderToast;
    private readonly DispatcherTimer _bannerTimer = new() { Interval = TimeSpan.FromSeconds(12) };
    private TrayNotifier? _tray;
    private readonly DispatcherTimer _reminderPollTimer = new() { Interval = TimeSpan.FromMinutes(30) };

    public MainWindow()
    {
        InitializeComponent();
        TabStrip.ItemsSource = _tabItems;
        BuildNavigation();
        ApplyMenuLayout(ThemeManager.MenuLayout);
        ClampToWorkingArea();
        DateText.Text = UiFormat.DateLong(DateTime.Today);
        AppServices.NavigationRequested += OnNavigationRequested;
        ThemeManager.ThemeChanged += OnThemeChanged;
        ThemeManager.MenuLayoutChanged += OnMenuLayoutChanged;
        SourceInitialized += (_, _) => WindowEffects.ApplyChrome(this);
        Closed += (_, _) =>
        {
            _bannerTimer.Stop();
            _reminderPollTimer.Stop();
            _tray?.Dispose();
            AppServices.NavigationRequested -= OnNavigationRequested;
            ThemeManager.ThemeChanged -= OnThemeChanged;
            ThemeManager.MenuLayoutChanged -= OnMenuLayoutChanged;
        };
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        WindowEffects.ApplyChrome(this);
        UpdateResponsiveChrome();
        if (Content is FrameworkElement content) ThemeManager.FadeIn(content, 240);
        InitializeTray();
        _ = LoadAsync();
    }

    /// <summary>
    /// Takes a local backup and pushes the encrypted copy to GitHub before the
    /// window actually closes. Closing is cancelled for the duration of the
    /// operation and retried once it finishes (or fails), so slow networks can
    /// never leave the process hanging half-closed.
    /// </summary>
    protected override async void OnClosing(CancelEventArgs e)
    {
        if (!_exitSyncFinished)
        {
            e.Cancel = true;
            if (_exitSyncStarted) return;
            _exitSyncStarted = true;

            BusyText.Text = "Ø¯Ø± Ø­Ø§Ù„ Ø³Ø§Ø®Øª Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ùˆ Ù‡Ù…Ú¯Ø§Ù…â€ŒØ³Ø§Ø²ÛŒ...";
            try
            {
                string? preparedBackup = null;
                var upload = true;

                // When the user asked to be prompted, prepare the exit backup
                // first so the question is only shown when data actually changed.
                var settings = await AppServices.Sync.GetSettingsAsync();
                if (settings.Enabled && settings.AutoPushOnExit && settings.IsConfigured && settings.AskBeforePush)
                {
                    var prepared = await AppServices.Sync.CreateExitBackupAsync();
                    if (prepared.Success && prepared.Value is not null)
                    {
                        preparedBackup = prepared.Value.BackupPath;
                        if (prepared.Value.Changed)
                        {
                            var answer = MessageBox.Show(
                                "Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ Ø§Ø² Ø¢Ø®Ø±ÛŒÙ† Ø§Ø±Ø³Ø§Ù„ ØªØºÛŒÛŒØ± Ú©Ø±Ø¯Ù‡â€ŒØ§Ù†Ø¯.\n" +
                                "Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø±Ù…Ø²Ù†Ú¯Ø§Ø±ÛŒâ€ŒØ´Ø¯Ù‡ Ø¨Ù‡ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ø§Ø±Ø³Ø§Ù„ Ø´ÙˆØ¯ØŸ\n\n" +
                                "Ø¯Ø± Ù‡Ø± ØµÙˆØ±Øª ÛŒÚ© Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ù…Ø­Ù„ÛŒ Ø³Ø§Ø®ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.",
                                "Ø§Ø±Ø³Ø§Ù„ Ø¨Ù‡ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨", MessageBoxButton.YesNo, MessageBoxImage.Question,
                                MessageBoxResult.Yes, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
                            upload = answer == MessageBoxResult.Yes;
                        }
                        else
                        {
                            upload = false;
                        }
                    }
                }

                BusyOverlay.Visibility = Visibility.Visible;
                ThemeManager.FadeIn(BusyOverlay, 120);

                var result = await AppServices.Sync.OnExitAsync(preparedBackup, upload);
                if (!result.Success && !string.IsNullOrWhiteSpace(result.Error))
                    _tray?.ShowBalloon("Ù‡Ù…Ú¯Ø§Ù…â€ŒØ³Ø§Ø²ÛŒ Ø§Ù†Ø¬Ø§Ù… Ù†Ø´Ø¯", result.Error);
            }
            catch
            {
                // A failed backup must never prevent the application from closing.
            }
            finally
            {
                _exitSyncFinished = true;
                Close();
            }
            return;
        }

        base.OnClosing(e);
    }

    private void InitializeTray()
    {
        try
        {
            _tray = new TrayNotifier("Ø¯Ø®Ù„ â€” Ø³Ø§Ù…Ø§Ù†Ù‡ Ø­Ø³Ø§Ø¨Ø¯Ø§Ø±ÛŒ");
            _tray.Clicked += () => Dispatcher.Invoke(ShowFromTray);
            _tray.DoubleClicked += () => Dispatcher.Invoke(ShowFromTray);
            _tray.RightClicked += () => Dispatcher.Invoke(ShowTrayMenu);
            _reminderPollTimer.Tick += async (_, _) => await PollRemindersAsync();
            _reminderPollTimer.Start();
        }
        catch
        {
            // Tray is optional; app must continue without it.
        }
    }

    private void ShowFromTray()
    {
        Show();
        WindowState = WindowState.Normal;
        Activate();
        _ = OpenRemindersAsync();
    }

    private void ShowTrayMenu()
    {
        var menu = new System.Windows.Controls.ContextMenu();
        var open = new System.Windows.Controls.MenuItem { Header = "Ø¨Ø§Ø² Ú©Ø±Ø¯Ù† Ø¯Ø®Ù„" };
        open.Click += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
        var reminders = new System.Windows.Controls.MenuItem { Header = "ÛŒØ§Ø¯Ø¢ÙˆØ±ÛŒâ€ŒÙ‡Ø§" };
        reminders.Click += async (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); await OpenRemindersAsync(); };
        var exit = new System.Windows.Controls.MenuItem { Header = "Ø®Ø±ÙˆØ¬" };
        exit.Click += (_, _) => Close();
        menu.Items.Add(open);
        menu.Items.Add(reminders);
        menu.Items.Add(new System.Windows.Controls.Separator());
        menu.Items.Add(exit);
        menu.IsOpen = true;
    }

    private async Task PollRemindersAsync()
    {
        try
        {
            _reminders = await AppServices.Reminders.GetAsync();
            UpdateReminderBadge();
            if (_reminders.TotalCount > 0)
                _tray?.ShowBalloon("ÛŒØ§Ø¯Ø¢ÙˆØ±ÛŒ Ø³Ø±Ø±Ø³ÛŒØ¯", _reminders.Headline);
        }
        catch { }
    }

    private async Task LoadAsync()
    {
        _ready = true;
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            if (settings.TryGetValue("company_name", out var name)) ApplyBusinessIdentity(name);
        }
        catch
        {
            // A missing settings table must not block the main window.
        }
        SyncNavigation("welcome");
        await NavigateAsync("welcome");
        await LoadRemindersAsync();
    }

    private void OnThemeChanged() => WindowEffects.ApplyChrome(this);

    private void OnMenuLayoutChanged() => ApplyMenuLayout(ThemeManager.MenuLayout);

    private void BuildNavigation()
    {
        RailList.ItemsSource = NavigationCatalog.Groups;
        PrimaryNavList.ItemsSource = NavigationCatalog.Groups;
        MenuList.ItemsSource = Array.Empty<NavItem>();
        SecondaryNavList.ItemsSource = Array.Empty<NavItem>();
    }

    /// <summary>
    /// Reworks the shell grid between the two supported menus without rebuilding
    /// the pages: a compact rail + submenu, or two stacked horizontal bars.
    /// </summary>
    private void ApplyMenuLayout(MenuLayoutKind layout)
    {
        var horizontal = layout == MenuLayoutKind.Horizontal;

        VerticalRailHost.Visibility = horizontal ? Visibility.Collapsed : Visibility.Visible;
        VerticalMenuHost.Visibility = horizontal ? Visibility.Collapsed : Visibility.Visible;
        PrimaryNavHost.Visibility = horizontal ? Visibility.Visible : Visibility.Collapsed;
        SecondaryNavHost.Visibility = horizontal ? Visibility.Visible : Visibility.Collapsed;
        HeaderBrand.Visibility = horizontal ? Visibility.Visible : Visibility.Collapsed;

        RailColumn.Width = new GridLength(horizontal ? 0 : 78);
        MenuColumn.Width = new GridLength(horizontal ? 0 : 218);
        PrimaryNavRow.Height = horizontal ? GridLength.Auto : new GridLength(0);
        SecondaryNavRow.Height = horizontal ? GridLength.Auto : new GridLength(0);

        Grid.SetColumn(HeaderHost, horizontal ? 0 : 2);
        Grid.SetColumnSpan(HeaderHost, horizontal ? 3 : 1);
        Grid.SetColumn(BodyHost, horizontal ? 0 : 2);
        Grid.SetColumnSpan(BodyHost, horizontal ? 3 : 1);

        if (horizontal) ThemeManager.FadeIn(BodyHost, 160);
        UpdateResponsiveChrome();
    }

    private void Group_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navSyncing || sender is not ListBox { SelectedItem: NavGroup group }) return;

        _navSyncing = true;
        try
        {
            RailList.SelectedItem = group;
            PrimaryNavList.SelectedItem = group;

            if (_activeGroup == group.Key) return;

            _activeGroup = group.Key;
            MenuGroupTitle.Text = group.Title;
            MenuList.ItemsSource = group.Items;
            SecondaryNavList.ItemsSource = group.Items;

            var current = group.Items.FirstOrDefault(item => item.Key == _currentPage);
            MenuList.SelectedItem = current;
            SecondaryNavList.SelectedItem = current;
        }
        finally
        {
            _navSyncing = false;
        }
    }

    private async void Page_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_navSyncing || !_ready) return;
        if (sender is not ListBox { SelectedItem: NavItem item }) return;
        await NavigateToAsync(item.Key);
    }

    /// <summary>Keeps every menu surface (rail, submenu, horizontal bars) on the same page.</summary>
    private void SyncNavigation(string key)
    {
        var group = NavigationCatalog.FindGroupFor(key);
        if (group is null) return;

        var item = group.Items.FirstOrDefault(entry => entry.Key == key);
        _navSyncing = true;
        try
        {
            if (_activeGroup != group.Key || !ReferenceEquals(MenuList.ItemsSource, group.Items))
            {
                _activeGroup = group.Key;
                MenuGroupTitle.Text = group.Title;
                MenuList.ItemsSource = group.Items;
                SecondaryNavList.ItemsSource = group.Items;
            }

            RailList.SelectedItem = group;
            PrimaryNavList.SelectedItem = group;
            MenuList.SelectedItem = item;
            SecondaryNavList.SelectedItem = item;
        }
        finally
        {
            _navSyncing = false;
        }
    }

    /// <summary>On 125%/150% Windows scaling the default size can exceed the desktop; fit it.</summary>
    private void ClampToWorkingArea()
    {
        var area = SystemParameters.WorkArea;
        if (area.Width <= 0 || area.Height <= 0) return;
        Width = Math.Min(Width, Math.Max(MinWidth, area.Width - 24));
        Height = Math.Min(Height, Math.Max(MinHeight, area.Height - 24));
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateResponsiveChrome();

    /// <summary>Keeps the title bar usable on 125%/150% Windows scaling by shedding low-priority actions.</summary>
    private void UpdateResponsiveChrome()
    {
        if (DatePill is null || QuickJournalButton is null || QuickInvoiceButton is null || LiveBadge is null)
            return;

        var width = ActualWidth > 0 ? ActualWidth : Width;
        DatePill.Visibility = width < 1240 ? Visibility.Collapsed : Visibility.Visible;
        QuickJournalButton.Visibility = width < 1160 ? Visibility.Collapsed : Visibility.Visible;
        QuickInvoiceButton.Visibility = width < 1060 ? Visibility.Collapsed : Visibility.Visible;
        LiveBadge.Visibility = width < 980 ? Visibility.Collapsed : Visibility.Visible;
    }

    public void ApplyBusinessIdentity(string? name)
    {
        var display = string.IsNullOrWhiteSpace(name) ? "Ø¯Ø®Ù„" : name.Trim();
        BusinessNameText.Text = FaText.Digits(display);
        HzBusinessNameText.Text = FaText.Digits(display);
        Title = $"{display} â€” Ø³Ø§Ù…Ø§Ù†Ù‡ Ø­Ø³Ø§Ø¨Ø¯Ø§Ø±ÛŒ";
    }

    private async void OnNavigationRequested(string page) => await NavigateToAsync(page);

    private async Task NavigateToAsync(string key, bool refreshExisting = false)
    {
        await NavigateAsync(key, refreshExisting);
    }

    private async Task NavigateAsync(string key, bool refreshExisting = false)
    {
        var active = ActiveTab;
        if (active is not null && active.Key == key)
        {
            SyncNavigation(key);
            if (active.Page is IRefreshablePage current)
                await SafeLoadAsync(current);
            return;
        }

        var existing = _tabItems.FirstOrDefault(tab => tab.Key == key);
        if (existing is not null)
        {
            ShowTab(existing);
            if (refreshExisting && existing.Page is IRefreshablePage refreshable)
                await SafeLoadAsync(refreshable);
            return;
        }

        var (page, title, subtitle) = CreatePage(key);
        var tab = new ShellTab(key, title, subtitle, page);
        _tabItems.Add(tab);
        PageHost.Children.Add(page);
        ShowTab(tab);
        ThemeManager.FadeSlideIn(page, 12);
        if (page is IRefreshablePage newPage)
            await SafeLoadAsync(newPage);
    }

    private static (UserControl Page, string Title, string Subtitle) CreatePage(string key) => key switch
    {
        "welcome" => (new WelcomeView(), "ØµÙØ­Ù‡ Ø§ØµÙ„ÛŒ", "Ø®ÙˆØ´ Ø¢Ù…Ø¯ÛŒØ¯Ø› Ù…ÛŒØ§Ù†Ø¨Ø±Ù‡Ø§ÛŒ Ø´Ø±ÙˆØ¹ Ùˆ ØªØµÙˆÛŒØ± Ø§Ø®ØªØµØ§ØµÛŒ ØµÙØ­Ù‡"),
        "invoices" => (new InvoicesView(), "ÙØ§Ú©ØªÙˆØ±Ù‡Ø§ Ùˆ ÙØ±ÙˆØ´", "ØµØ¯ÙˆØ±ØŒ Ù¾ÛŒÚ¯ÛŒØ±ÛŒ Ùˆ Ú†Ø§Ù¾ ÙØ§Ú©ØªÙˆØ±Ù‡Ø§ÛŒ ÙØ±ÙˆØ´ Ùˆ Ø®Ø±ÛŒØ¯"),
        "products" => (new ProductsView(), "Ú©Ø§Ù„Ø§Ù‡Ø§ Ùˆ Ø®Ø¯Ù…Ø§Øª", "Ú©Ø§ØªØ§Ù„ÙˆÚ¯ Ø§Ù‚Ù„Ø§Ù… Ù‚Ø§Ø¨Ù„ Ø§Ø³ØªÙØ§Ø¯Ù‡ Ø¯Ø± Ø±Ø¯ÛŒÙâ€ŒÙ‡Ø§ÛŒ ÙØ§Ú©ØªÙˆØ±"),
        "inventory" => (new InventoryView(), "Ø§Ù†Ø¨Ø§Ø± Ùˆ Ù…ÙˆØ¬ÙˆØ¯ÛŒ", "Ù…ÙˆØ¬ÙˆØ¯ÛŒ Ú©Ø§Ù„Ø§Ù‡Ø§ØŒ Ú¯Ø±Ø¯Ø´ Ø§Ù†Ø¨Ø§Ø± Ùˆ Ø§ØµÙ„Ø§Ø­ Ø´Ù…Ø§Ø±Ø´ Ø¯ÙˆØ±Ù‡â€ŒØ§ÛŒ"),
        "parties" => (new PartiesView(), "Ø§Ø´Ø®Ø§Øµ Ùˆ Ø·Ø±Ù Ø­Ø³Ø§Ø¨â€ŒÙ‡Ø§", "Ù…Ø¯ÛŒØ±ÛŒØª Ù…Ø´ØªØ±ÛŒØ§Ù†ØŒ ØªØ§Ù…ÛŒÙ†â€ŒÚ©Ù†Ù†Ø¯Ú¯Ø§Ù† Ùˆ Ù…Ø§Ù†Ø¯Ù‡ Ø­Ø³Ø§Ø¨â€ŒÙ‡Ø§"),
        "cheques" => (new ChequesView(), "Ù…Ø¯ÛŒØ±ÛŒØª Ú†Ú©â€ŒÙ‡Ø§", "Ú†Ú©â€ŒÙ‡Ø§ÛŒ Ø¯Ø±ÛŒØ§ÙØªÛŒ Ùˆ Ù¾Ø±Ø¯Ø§Ø®ØªÛŒØŒ ÙˆØµÙˆÙ„ Ùˆ Ø¨Ø±Ú¯Ø´Øª"),
        "installments" => (new InstallmentsView(), "Ø¯ÙØªØ± Ø§Ù‚Ø³Ø§Ø·", "Ù¾ÛŒÚ¯ÛŒØ±ÛŒ Ø·Ø±Ø­â€ŒÙ‡Ø§ÛŒ Ø§Ù‚Ø³Ø§Ø·ÛŒ Ùˆ Ø³Ø±Ø±Ø³ÛŒØ¯ Ù¾Ø±Ø¯Ø§Ø®Øªâ€ŒÙ‡Ø§"),
        "treasury" => (new TreasuryView(), "Ø¨Ø§Ù†Ú© Ùˆ ØµÙ†Ø¯ÙˆÙ‚", "Ù…Ø¯ÛŒØ±ÛŒØª Ø­Ø³Ø§Ø¨â€ŒÙ‡Ø§ÛŒ Ø¨Ø§Ù†Ú©ÛŒØŒ ØµÙ†Ø¯ÙˆÙ‚â€ŒÙ‡Ø§ Ùˆ Ù…ÙˆØ¬ÙˆØ¯ÛŒâ€ŒÙ‡Ø§"),
        "transactions" => (new TransactionsView(), "ØªØ±Ø§Ú©Ù†Ø´â€ŒÙ‡Ø§ÛŒ Ù…Ø§Ù„ÛŒ", "Ø«Ø¨Øª Ùˆ Ù¾ÛŒÚ¯ÛŒØ±ÛŒ Ø¯Ø±ÛŒØ§ÙØªâ€ŒÙ‡Ø§ØŒ Ù¾Ø±Ø¯Ø§Ø®Øªâ€ŒÙ‡Ø§ Ùˆ Ø§Ù†ØªÙ‚Ø§Ù„â€ŒÙ‡Ø§"),
        "assets" => (new FixedAssetsView(), "Ø¯Ø§Ø±Ø§ÛŒÛŒâ€ŒÙ‡Ø§ÛŒ Ø«Ø§Ø¨Øª", "Ø«Ø¨Øª Ø¯Ø§Ø±Ø§ÛŒÛŒØŒ Ø§Ø³ØªÙ‡Ù„Ø§Ú© Ù…Ø§Ù‡Ø§Ù†Ù‡ Ùˆ Ø§Ø±Ø²Ø´ Ø¯ÙØªØ±ÛŒ"),
        "payroll" => (new PayrollView(), "Ø­Ù‚ÙˆÙ‚ Ùˆ Ø¯Ø³ØªÙ…Ø²Ø¯", "Ø«Ø¨Øª ÙÛŒØ´ Ø­Ù‚ÙˆÙ‚ÛŒ Ùˆ ØµØ¯ÙˆØ± Ø®ÙˆØ¯Ú©Ø§Ø± Ø³Ù†Ø¯ Ù‡Ø²ÛŒÙ†Ù‡ Ø­Ù‚ÙˆÙ‚"),
        "accounting" => (new AccountingView(), "Ø¯ÙØªØ±Ø¯Ø§Ø±ÛŒ Ùˆ Ú©Ø¯ÛŒÙ†Ú¯ Ø­Ø³Ø§Ø¨â€ŒÙ‡Ø§", "Ú©Ø¯ÛŒÙ†Ú¯ Ø¬Ø§Ù…Ø¹ØŒ Ø§Ø³Ù†Ø§Ø¯ Ø¯ÙˆØ¨Ù„ Ùˆ Ø¯ÙØªØ± Ù…Ø¹ÛŒÙ†"),
        "reports" => (new ReportsView(), "Ú¯Ø²Ø§Ø±Ø´â€ŒÙ‡Ø§ÛŒ Ù…Ø§Ù„ÛŒ", "ØªØ±Ø§Ø² Ø¢Ø²Ù…Ø§ÛŒØ´ÛŒØŒ Ø³ÙˆØ¯ Ùˆ Ø²ÛŒØ§Ù† Ùˆ ØªØ±Ø§Ø²Ù†Ø§Ù…Ù‡"),
        "help" => (new HelpView(), "Ø±Ø§Ù‡Ù†Ù…Ø§ Ùˆ Ù¾Ø´ØªÛŒØ¨Ø§Ù†ÛŒ", "Ù…ÛŒØ§Ù†Ø¨Ø±Ù‡Ø§ØŒ Ù†Ú©Ø§Øª Ù…Ù‡Ù… Ùˆ Ø±Ø§Ù‡Ù†Ù…Ø§ÛŒ Ø¨Ø®Ø´â€ŒÙ‡Ø§ÛŒ Ø¨Ø±Ù†Ø§Ù…Ù‡"),
        "settings" => (new SettingsView(), "ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ùˆ Ù¾Ø´ØªÛŒØ¨Ø§Ù†â€ŒÚ¯ÛŒØ±ÛŒ", "Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ú©Ø³Ø¨â€ŒÙˆÚ©Ø§Ø±ØŒ Ù¾Ø´ØªÛŒØ¨Ø§Ù†â€ŒÚ¯ÛŒØ±ÛŒØŒ Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ùˆ Ø±ÛŒØ³Øª Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§"),
        _ => (new DashboardView(), "Ø¯Ø§Ø´Ø¨ÙˆØ±Ø¯", "Ù†Ù…Ø§ÛŒ Ú©Ù„ÛŒ ÙˆØ¶Ø¹ÛŒØª Ù…Ø§Ù„ÛŒ Ú©Ø³Ø¨â€ŒÙˆÚ©Ø§Ø± Ø´Ù…Ø§")
    };

    /// <summary>Activates an existing tab without recreating or reloading its page.</summary>
    private void ShowTab(ShellTab tab)
    {
        foreach (var item in _tabItems)
            item.IsActive = ReferenceEquals(item, tab);

        foreach (var child in PageHost.Children)
        {
            if (child is FrameworkElement element)
                element.Visibility = ReferenceEquals(element, tab.Page) ? Visibility.Visible : Visibility.Collapsed;
        }

        _currentPage = tab.Key;
        PageTitleText.Text = tab.Title;
        PageSubtitleText.Text = tab.Subtitle;
        SyncNavigation(tab.Key);
    }

    private void Tab_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        if (sender is FrameworkElement { DataContext: ShellTab tab })
            ShowTab(tab);
    }

    private async void TabClose_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;
        if (sender is FrameworkElement { DataContext: ShellTab tab })
            await CloseTabAsync(tab);
    }

    private async Task CloseTabAsync(ShellTab tab)
    {
        var index = _tabItems.IndexOf(tab);
        if (index < 0) return;

        var wasActive = tab.IsActive;
        _tabItems.RemoveAt(index);
        PageHost.Children.Remove(tab.Page);
        tab.IsActive = false;
        if (!wasActive) return;

        if (_tabItems.Count > 0)
        {
            ShowTab(_tabItems[Math.Min(index, _tabItems.Count - 1)]);
            return;
        }

        _currentPage = string.Empty;
        await NavigateAsync("welcome");
    }

    private static bool IsInsideButton(DependencyObject? source)
    {
        while (source is not null)
        {
            if (source is Button) return true;
            source = source is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(source)
                : LogicalTreeHelper.GetParent(source);
        }
        return false;
    }

    private async Task SafeLoadAsync(IRefreshablePage page)
    {
        BusyOverlay.Visibility = Visibility.Visible;
        ThemeManager.FadeIn(BusyOverlay, 120);
        try
        {
            await page.RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø¨Ø§Ø±Ú¯Ø°Ø§Ø±ÛŒ Ø§Ø·Ù„Ø§Ø¹Ø§Øª ØµÙØ­Ù‡ Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
        finally
        {
            BusyOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async Task LoadRemindersAsync()
    {
        try
        {
            _reminders = await AppServices.Reminders.GetAsync();
            UpdateReminderBadge();

            string? dismissedDate = null;
            try
            {
                var settings = await AppServices.Maintenance.GetSettingsAsync();
                settings.TryGetValue("reminders_dismissed_date", out dismissedDate);
            }
            catch
            {
                // Settings are optional for reminders.
            }

            var dismissedToday = string.Equals(dismissedDate, DateTime.Today.ToString("yyyy-MM-dd"),
                StringComparison.OrdinalIgnoreCase);
            if (_reminders.TotalCount > 0 && !dismissedToday)
            {
                ShowReminderBanner();
                ShowReminderToast();
                _tray?.ShowBalloon("ÛŒØ§Ø¯Ø¢ÙˆØ±ÛŒ Ø³Ø±Ø±Ø³ÛŒØ¯", _reminders.Headline);
            }
            else if (_reminders.TotalCount > 0)
            {
                _tray?.ShowBalloon("ÛŒØ§Ø¯Ø¢ÙˆØ±ÛŒ Ø³Ø±Ø±Ø³ÛŒØ¯", _reminders.Headline);
            }
            else
                ReminderBanner.Visibility = Visibility.Collapsed;
        }
        catch
        {
            ReminderBanner.Visibility = Visibility.Collapsed;
            ReminderBadge.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateReminderBadge()
    {
        var count = _reminders?.TotalCount ?? 0;
        if (count <= 0)
        {
            ReminderBadge.Visibility = Visibility.Collapsed;
            return;
        }
        ReminderBadgeText.Text = count > 99 ? "Û¹Û¹+" : UiFormat.Number(count);
        ReminderBadge.Visibility = Visibility.Visible;
        RemindersButton.ToolTip = _reminders!.Headline;
    }

    private void ShowReminderBanner()
    {
        if (_reminders is null) return;
        ReminderBannerTitle.Text = FaText.Digits(_reminders.Headline);
        ReminderBannerDetail.Text = "Ø¬Ù…Ø¹ Ù…Ø¨Ù„Øº " + UiFormat.Money(_reminders.TotalAmount) +
                                   "  Â·  Ø¨Ø±Ø§ÛŒ Ø¯ÛŒØ¯Ù† Ø¬Ø²Ø¦ÛŒØ§Øª Ú©Ù„ÛŒÚ© Ú©Ù†ÛŒØ¯";
        ReminderBanner.Visibility = Visibility.Visible;
        ReminderBanner.MouseEnter -= ReminderBanner_MouseEnter;
        ReminderBanner.MouseLeave -= ReminderBanner_MouseLeave;
        ReminderBanner.MouseEnter += ReminderBanner_MouseEnter;
        ReminderBanner.MouseLeave += ReminderBanner_MouseLeave;
        ThemeManager.FadeSlideIn(ReminderBanner, 8, 180);
        StartBannerTimer();
    }

    private void StartBannerTimer()
    {
        _bannerTimer.Stop();
        _bannerTimer.Tick -= BannerTimer_Tick;
        _bannerTimer.Tick += BannerTimer_Tick;
        _bannerTimer.Start();
    }

    private void BannerTimer_Tick(object? sender, EventArgs e)
    {
        _bannerTimer.Stop();
        if (ReminderBanner.IsMouseOver) return;
        ReminderBanner.Visibility = Visibility.Collapsed;
    }

    private void ReminderBanner_MouseEnter(object sender, MouseEventArgs e) => _bannerTimer.Stop();
    private void ReminderBanner_MouseLeave(object sender, MouseEventArgs e) => StartBannerTimer();

    private void ShowReminderToast()
    {
        if (_reminders is null || _reminders.TotalCount == 0) return;
        if (_reminderToast is { IsVisible: true }) return;
        if (WindowState == WindowState.Minimized) return;

        _reminderToast = new ReminderToastWindow(_reminders,
            async () => await OpenRemindersAsync());
        _reminderToast.Closed += (_, _) => _reminderToast = null;
        _reminderToast.Show();
    }

    private async void Reminders_Click(object sender, RoutedEventArgs e) => await OpenRemindersAsync();

    private async Task OpenRemindersAsync()
    {
        if (_reminders is null)
            await LoadRemindersAsync();
        if (_reminders is null) return;

        var dialog = new RemindersWindow(_reminders) { Owner = this };
        if (dialog.ShowDialog() == true && dialog.NavigationKey is { } key)
            await NavigateToAsync(key);
    }

    private async void DismissReminders_Click(object sender, RoutedEventArgs e)
    {
        ReminderBanner.Visibility = Visibility.Collapsed;
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(new Dictionary<string, string>
            {
                ["reminders_dismissed_date"] = DateTime.Today.ToString("yyyy-MM-dd")
            });
        }
        catch
        {
            // Dismissing for the current session still works without persisting.
        }
    }

    private async void Search_Click(object sender, RoutedEventArgs e) => await OpenSearchAsync();

    private async Task OpenSearchAsync()
    {
        var dialog = new GlobalSearchWindow { Owner = this };
        if (dialog.ShowDialog() != true) return;

        if (dialog.NavigationKey is { } key)
        {
            await NavigateToAsync(key);
            return;
        }

        if (dialog.SelectedRecord is { } record)
            await OpenSearchRecordAsync(record);
    }

    private async Task OpenSearchRecordAsync(SearchResult record)
    {
        try
        {
            switch (record.Kind)
            {
                case "party":
                    new PartyStatementWindow(record.Id) { Owner = this }.ShowDialog();
                    break;
                case "product":
                    new ProductStatementWindow(record.Id) { Owner = this }.ShowDialog();
                    break;
                case "invoice":
                    new InvoiceEditorWindow(record.Id) { Owner = this }.ShowDialog();
                    break;
                case "cheque":
                    new ChequeEditorWindow(record.Id) { Owner = this }.ShowDialog();
                    break;
            }
            if (ActiveTab?.Page is IRefreshablePage page)
                await SafeLoadAsync(page);
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø¨Ø§Ø²Ú©Ø±Ø¯Ù† Ù†ØªÛŒØ¬Ù‡ Ø¬Ø³ØªØ¬Ùˆ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
    }

    private async void QuickInvoice_Click(object sender, RoutedEventArgs e) => await NewInvoiceAsync();

    private async Task NewInvoiceAsync()
    {
        var dialog = new InvoiceEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            await NavigateToAsync("invoices", refreshExisting: true);
    }

    private async void QuickJournal_Click(object sender, RoutedEventArgs e) => await NewJournalAsync();

    private async Task NewJournalAsync()
    {
        var dialog = new JournalEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            await NavigateToAsync("accounting", refreshExisting: true);
    }

    private async void ContextRefresh_Click(object sender, RoutedEventArgs e)
    {
        if (ActiveTab?.Page is IRefreshablePage page) await SafeLoadAsync(page);
    }

    private async void ContextSearch_Click(object sender, RoutedEventArgs e) => await OpenSearchAsync();
    private async void ContextNewInvoice_Click(object sender, RoutedEventArgs e) => await NewInvoiceAsync();
    private async void ContextNewJournal_Click(object sender, RoutedEventArgs e) => await NewJournalAsync();
    private async void ContextReminders_Click(object sender, RoutedEventArgs e) => await OpenRemindersAsync();
    private async void ContextSettings_Click(object sender, RoutedEventArgs e) => await NavigateToAsync("settings");
    private async void ContextHelp_Click(object sender, RoutedEventArgs e) => await NavigateToAsync("help");

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F1)
        {
            await NavigateToAsync("help");
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F5)
        {
            if (ActiveTab?.Page is IRefreshablePage page) await SafeLoadAsync(page);
            e.Handled = true;
            return;
        }

        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;

        if (e.Key == Key.K)
        {
            await OpenSearchAsync();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.N)
        {
            await NewInvoiceAsync();
            e.Handled = true;
            return;
        }
        if (e.Key == Key.J)
        {
            await NewJournalAsync();
            e.Handled = true;
            return;
        }

        var index = e.Key switch
        {
            >= Key.D1 and <= Key.D9 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad9 => e.Key - Key.NumPad1,
            _ => -1
        };
        if (index >= 0 && index < ShortcutPages.Length)
        {
            await NavigateToAsync(ShortcutPages[index]);
            e.Handled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is Button) return;
        if (e.ClickCount == 2) Maximize_Click(sender, e);
        else if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object sender, EventArgs e)
    {
        if (MaximizeButton is null) return;
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "â" : "â–¡";
    }
}
