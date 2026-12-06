using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Desktop.Views;

namespace Dakhl.Desktop;

public partial class MainWindow : Window
{
    private bool _ready;
    private string _currentPage = "dashboard";

    public MainWindow()
    {
        InitializeComponent();
        DateText.Text = UiFormat.DateLong(DateTime.Today);
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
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
    }

    public void ApplyBusinessIdentity(string? name)
    {
        var display = string.IsNullOrWhiteSpace(name) ? "دخل" : name.Trim();
        BusinessNameText.Text = display;
        Title = $"{display} — سامانه حسابداری";
    }

    private async void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string key }) return;
        await NavigateAsync(key);
    }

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
        page.Opacity = 0;
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
        if (page is IRefreshablePage refreshable) await SafeLoadAsync(refreshable);
    }

    private async Task SafeLoadAsync(IRefreshablePage page)
    {
        BusyOverlay.Visibility = Visibility.Visible;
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

    private async void QuickInvoice_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new InvoiceEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            await NavigateAsync("invoices");
    }

    private async void QuickJournal_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new JournalEditorWindow { Owner = this };
        if (dialog.ShowDialog() == true)
            await NavigateAsync("accounting");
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
