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
    private readonly DispatcherTimer _maintenanceTimer = new() { Interval = TimeSpan.FromMinutes(60) };
    private IReadOnlyList<NavGroup> _groups = NavigationCatalog.Groups;
    private string? _companyName;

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
            _maintenanceTimer.Stop();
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
        // Keeps the daily automatic backup/pruning working even when the app
        // stays open across midnight without being restarted.
        _maintenanceTimer.Tick += async (_, _) => await RunPeriodicMaintenanceAsync();
        _maintenanceTimer.Start();
        _ = LoadAsync();
    }

    private async Task RunPeriodicMaintenanceAsync()
    {
        try
        {
            var result = await AppServices.Maintenance.RunStartupMaintenanceAsync();
            if (result.AutoBackupCreated)
                _tray?.ShowBalloon("پشتیبان‌گیری خودکار", "نسخه پشتیبان روزانه ساخته شد.");
        }
        catch
        {
            // Periodic maintenance must never interrupt the user's work.
        }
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

            BusyText.Text = "در حال ساخت نسخه پشتیبان و همگام‌سازی...";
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
                                "داده‌ها از آخرین ارسال تغییر کرده‌اند.\n" +
                                "نسخه پشتیبان رمزنگاری‌شده به گیت‌هاب ارسال شود؟\n\n" +
                                "در هر صورت یک نسخه پشتیبان محلی ساخته می‌شود.",
                                "ارسال به گیت‌هاب", MessageBoxButton.YesNo, MessageBoxImage.Question,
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
                    _tray?.ShowBalloon("همگام‌سازی انجام نشد", result.Error);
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
            _tray = new TrayNotifier("دخل — سامانه حسابداری");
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
        var open = new System.Windows.Controls.MenuItem { Header = "باز کردن دخل" };
        open.Click += (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); };
        var reminders = new System.Windows.Controls.MenuItem { Header = "یادآوری‌ها" };
        reminders.Click += async (_, _) => { Show(); WindowState = WindowState.Normal; Activate(); await OpenRemindersAsync(); };
        var exit = new System.Windows.Controls.MenuItem { Header = "خروج" };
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
                _tray?.ShowBalloon("یادآوری سررسید", _reminders.Headline);
        }
        catch { }
    }

    private async Task LoadAsync()
    {
        _ready = true;
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            if (settings.TryGetValue("company_name", out var name))
            {
                _companyName = name;
                ApplyBusinessIdentity(name);
            }
        }
        catch
        {
            // A missing settings block must not block the main window.
        }
        RefreshCurrentUserUi();
        SyncNavigation("welcome");
        await NavigateAsync("welcome");
        await LoadRemindersAsync();
    }

    private void RefreshCurrentUserUi()
    {
        if (UserNameText is not null)
            UserNameText.Text = FaText.Digits(AccessControl.CurrentUser?.DisplayName ?? "کاربر");
        var tooltip = AccessControl.CurrentUser is { } u
            ? $"{u.DisplayName} — {u.RoleName} (برای تغییر کاربر کلیک کنید)"
            : "تغییر کاربر";
        if (UserButton is not null) UserButton.ToolTip = FaText.Digits(tooltip);
    }

    private async void SwitchUser_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var activeUsers = await AppServices.Users.GetActiveAsync();
            if (activeUsers.Count == 0)
            {
                UiMessage.Error("کاربر فعالی برای ورود وجود ندارد.");
                return;
            }
            var dialog = new LoginWindow(activeUsers, _companyName, allowAppExit: false) { Owner = this };
            if (dialog.ShowDialog() != true || dialog.AuthenticatedUser is null) return;
            AccessControl.SetUser(dialog.AuthenticatedUser);
            BuildNavigation();
            RefreshCurrentUserUi();
            _ready = true;
            SyncNavigation("welcome");
            await NavigateAsync("welcome");
            await LoadRemindersAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("تغییر کاربر ناموفق بود:\n" + ex.Message);
        }
    }

    private void OnThemeChanged() => WindowEffects.ApplyChrome(this);

    private void OnMenuLayoutChanged() => ApplyMenuLayout(ThemeManager.MenuLayout);

    private void BuildNavigation()
    {
        _groups = NavigationCatalog.Groups
            .Select(group => group with
            {
                Items = group.Items.Where(item => AccessControl.CanAccessPage(item.Key)).ToList()
            })
            .Where(group => group.Items.Count > 0)
            .ToList();
        RailList.ItemsSource = _groups;
        PrimaryNavList.ItemsSource = _groups;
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
        var group = _groups.FirstOrDefault(g => g.Items.Any(item => item.Key == key));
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
        var display = string.IsNullOrWhiteSpace(name) ? "دخل" : name.Trim();
        BusinessNameText.Text = FaText.Digits(display);
        HzBusinessNameText.Text = FaText.Digits(display);
        Title = $"{display} — سامانه حسابداری";
    }

    private async void OnNavigationRequested(string page) => await NavigateToAsync(page);

    private async Task NavigateToAsync(string key, bool refreshExisting = false)
    {
        if (!AccessControl.CanAccessPage(key))
        {
            UiMessage.Error(Dakhl.Application.AccessSession.DeniedMessage, "عدم دسترسی");
            return;
        }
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
        "welcome" => (new WelcomeView(), "صفحه اصلی", "خوش آمدید؛ میانبرهای شروع و تصویر اختصاصی صفحه"),
        "invoices" => (new InvoicesView(), "فاکتورها و فروش", "صدور، پیگیری و چاپ فاکتورهای فروش و خرید"),
        "products" => (new ProductsView(), "کالاها و خدمات", "کاتالوگ اقلام قابل استفاده در ردیف‌های فاکتور"),
        "inventory" => (new InventoryView(), "انبار و موجودی", "موجودی کالاها، گردش انبار و اصلاح شمارش دوره‌ای"),
        "parties" => (new PartiesView(), "اشخاص و طرف حساب‌ها", "مدیریت مشتریان، تامین‌کنندگان و مانده حساب‌ها"),
        "cheques" => (new ChequesView(), "مدیریت چک‌ها", "چک‌های دریافتی و پرداختی، وصول و برگشت"),
        "installments" => (new InstallmentsView(), "دفتر اقساط", "پیگیری طرح‌های اقساطی و سررسید پرداخت‌ها"),
        "treasury" => (new TreasuryView(), "بانک و صندوق", "مدیریت حساب‌های بانکی، صندوق‌ها و موجودی‌ها"),
        "transactions" => (new TransactionsView(), "تراکنش‌های مالی", "ثبت و پیگیری دریافت‌ها، پرداخت‌ها و انتقال‌ها"),
        "assets" => (new FixedAssetsView(), "دارایی‌های ثابت", "ثبت دارایی، استهلاک ماهانه و ارزش دفتری"),
        "payroll" => (new PayrollView(), "حقوق و دستمزد", "ثبت فیش حقوقی و صدور خودکار سند هزینه حقوق"),
        "accounting" => (new AccountingView(), "دفترداری و کدینگ حساب‌ها", "کدینگ جامع، اسناد دوبل و دفتر معین"),
        "reports" => (new ReportsView(), "گزارش‌های مالی", "تراز آزمایشی، سود و زیان و ترازنامه"),
        "help" => (new HelpView(), "راهنما و پشتیبانی", "میانبرها، نکات مهم و راهنمای بخش‌های برنامه"),
        "settings" => (new SettingsView(), "تنظیمات و پشتیبان‌گیری", "اطلاعات کسب‌وکار، پشتیبان‌گیری، بازیابی و ریست داده‌ها"),
        _ => (new DashboardView(), "داشبورد", "نمای کلی وضعیت مالی کسب‌وکار شما")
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
            UiMessage.Error("بارگذاری اطلاعات صفحه با خطا مواجه شد:\n" + ex.Message);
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
                _tray?.ShowBalloon("یادآوری سررسید", _reminders.Headline);
            }
            else if (_reminders.TotalCount > 0)
            {
                _tray?.ShowBalloon("یادآوری سررسید", _reminders.Headline);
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
        ReminderBadgeText.Text = count > 99 ? "۹۹+" : UiFormat.Number(count);
        ReminderBadge.Visibility = Visibility.Visible;
        RemindersButton.ToolTip = _reminders!.Headline;
    }

    private void ShowReminderBanner()
    {
        if (_reminders is null) return;
        ReminderBannerTitle.Text = FaText.Digits(_reminders.Headline);
        ReminderBannerDetail.Text = "جمع مبلغ " + UiFormat.Money(_reminders.TotalAmount) +
                                   "  ·  برای دیدن جزئیات کلیک کنید";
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
            UiMessage.Error("بازکردن نتیجه جستجو ناموفق بود:\n" + ex.Message);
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
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "❐" : "□";
    }
}
