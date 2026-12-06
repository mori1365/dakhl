using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Desktop.Views;

namespace Dakhl.Desktop;

public partial class MainWindow : Window
{
    private static readonly string[] ShortcutPages =
    {
        "dashboard", "invoices", "products", "parties", "cheques",
        "installments", "treasury", "transactions", "accounting"
    };

    private bool _ready;
    private string _currentPage = "dashboard";
    private ReminderSummary? _reminders;

    public MainWindow()
    {
        InitializeComponent();
        ClampToWorkingArea();
        DateText.Text = UiFormat.DateLong(DateTime.Today);
        AppServices.NavigationRequested += OnNavigationRequested;
        ThemeManager.ThemeChanged += OnThemeChanged;
        SourceInitialized += (_, _) => WindowEffects.ApplyChrome(this);
        Closed += (_, _) =>
        {
            AppServices.NavigationRequested -= OnNavigationRequested;
            ThemeManager.ThemeChanged -= OnThemeChanged;
        };
    }

    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        WindowEffects.ApplyChrome(this);
        UpdateResponsiveChrome();
        if (Content is FrameworkElement content) ThemeManager.FadeIn(content, 240);
        _ = LoadAsync();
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
        NavDashboard.IsChecked = true;
        await NavigateAsync("dashboard");
        await LoadRemindersAsync();
    }

    private void OnThemeChanged() => WindowEffects.ApplyChrome(this);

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
        BusinessNameText.Text = display;
        Title = $"{display} — سامانه حسابداری";
    }

    private async void OnNavigationRequested(string page) => await NavigateToAsync(page);

    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string key }) return;
        await NavigateAsync(key);
    }

    private async Task NavigateToAsync(string key)
    {
        if (NavButtonFor(key) is { } button && button.IsChecked != true)
        {
            var ready = _ready;
            _ready = false;
            button.IsChecked = true;
            _ready = ready;
        }
        await NavigateAsync(key);
    }

    private RadioButton? NavButtonFor(string key) => key switch
    {
        "dashboard" => NavDashboard,
        "settings" => NavSettings,
        "invoices" => NavInvoices,
        "products" => NavProducts,
        "parties" => NavParties,
        "cheques" => NavCheques,
        "installments" => NavInstallments,
        "treasury" => NavTreasury,
        "transactions" => NavTransactions,
        "accounting" => NavAccounting,
        "reports" => NavReports,
        _ => null
    };

    private async Task NavigateAsync(string key)
    {
        if (PageHost.Content is IRefreshablePage current && key == _currentPage)
        {
            await SafeLoadAsync(current);
            return;
        }

        _currentPage = key;
        UserControl page;
        (string title, string subtitle) header;
        switch (key)
        {
            case "invoices":
                page = new InvoicesView();
                header = ("فاکتورها و فروش", "صدور، پیگیری و چاپ فاکتورهای فروش و خرید");
                break;
            case "products":
                page = new ProductsView();
                header = ("کالاها و خدمات", "کاتالوگ اقلام قابل استفاده در ردیف‌های فاکتور");
                break;
            case "parties":
                page = new PartiesView();
                header = ("اشخاص و طرف حساب‌ها", "مدیریت مشتریان، تامین‌کنندگان و مانده حساب‌ها");
                break;
            case "cheques":
                page = new ChequesView();
                header = ("مدیریت چک‌ها", "چک‌های دریافتی و پرداختی، وصول و برگشت");
                break;
            case "installments":
                page = new InstallmentsView();
                header = ("دفتر اقساط", "پیگیری طرح‌های اقساطی و سررسید پرداخت‌ها");
                break;
            case "treasury":
                page = new TreasuryView();
                header = ("بانک و صندوق", "مدیریت حساب‌های بانکی، صندوق‌ها و موجودی‌ها");
                break;
            case "transactions":
                page = new TransactionsView();
                header = ("تراکنش‌های مالی", "ثبت و پیگیری دریافت‌ها، پرداخت‌ها و انتقال‌ها");
                break;
            case "accounting":
                page = new AccountingView();
                header = ("دفترداری و کدینگ حساب‌ها", "کدینگ جامع، اسناد دوبل و دفتر معین");
                break;
            case "reports":
                page = new ReportsView();
                header = ("گزارش‌های مالی", "تراز آزمایشی، سود و زیان و ترازنامه");
                break;
            case "settings":
                page = new SettingsView();
                header = ("تنظیمات و پشتیبان‌گیری", "اطلاعات کسب‌وکار، پشتیبان‌گیری، بازیابی و ریست داده‌ها");
                break;
            default:
                page = new DashboardView();
                header = ("داشبورد", "نمای کلی وضعیت مالی کسب‌وکار شما");
                break;
        }

        PageTitleText.Text = header.title;
        PageSubtitleText.Text = header.subtitle;
        PageHost.Content = page;
        ThemeManager.FadeSlideIn(page, 12);
        if (page is IRefreshablePage refreshable) await SafeLoadAsync(refreshable);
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
                ShowReminderBanner();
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
        ReminderBadgeText.Text = count > 99 ? "99+" : count.ToString();
        ReminderBadge.Visibility = Visibility.Visible;
        RemindersButton.ToolTip = _reminders!.Headline;
    }

    private void ShowReminderBanner()
    {
        if (_reminders is null) return;
        ReminderBannerTitle.Text = _reminders.Headline;
        ReminderBannerDetail.Text = "جمع مبلغ " + UiFormat.Money(_reminders.TotalAmount) +
                                   "  ·  برای دیدن جزئیات کلیک کنید";
        ReminderBanner.Visibility = Visibility.Visible;
        ThemeManager.FadeSlideIn(ReminderBanner, 8, 180);
    }

    private async void Reminders_Click(object sender, RoutedEventArgs e)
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
            if (PageHost.Content is IRefreshablePage page)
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
            await NavigateToAsync("invoices");
    }

    private async void QuickJournal_Click(object sender, RoutedEventArgs e) => await NewJournalAsync();

    private async Task NewJournalAsync()
    {
        var dialog = new JournalEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            await NavigateToAsync("accounting");
    }

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            if (PageHost.Content is IRefreshablePage page) await SafeLoadAsync(page);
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
