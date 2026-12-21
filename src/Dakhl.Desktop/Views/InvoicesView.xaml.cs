using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Views;

public partial class InvoicesView : UserControl, IRefreshablePage
{
    private List<Invoice> _all = new();

    public InvoicesView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        _all = await AppServices.Invoices.GetAllAsync();
        CountText.Text = UiFormat.Number(_all.Count);
        var posted = _all.Where(i => i.Status == InvoiceStatus.Posted).ToList();
        var sales = posted.Where(i => i.Type == InvoiceType.Sale).Sum(i => i.Total)
                    - posted.Where(i => i.Type == InvoiceType.SaleReturn).Sum(i => i.Total);
        var purchases = posted.Where(i => i.Type == InvoiceType.Purchase).Sum(i => i.Total)
                        - posted.Where(i => i.Type == InvoiceType.PurchaseReturn).Sum(i => i.Total);
        var remaining = posted.Where(i => i.Type is InvoiceType.Sale or InvoiceType.SaleReturn)
            .Sum(i => i.Type == InvoiceType.Sale ? i.Remaining : -i.Remaining);
        SalesTotalText.Text = UiFormat.Money(Math.Max(0, sales));
        PurchaseTotalText.Text = UiFormat.Money(Math.Max(0, purchases));
        RemainingText.Text = UiFormat.Money(Math.Max(0, remaining));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (InvoicesGrid is null || EmptyPanel is null) return;

        var search = FaText.NormalizeDigits(Search.Text?.Trim() ?? "");
        var type = TypeFilter.SelectedItem is ComboBoxItem { Tag: string typeTag } && int.TryParse(typeTag, out var t) ? t : 0;
        var status = StatusFilter.SelectedItem is ComboBoxItem { Tag: string statusTag } && int.TryParse(statusTag, out var s) ? s : -1;

        var filtered = _all.Where(i => type == 0 || (int)i.Type == type)
            .Where(i => status == -1 || (int)i.Status == status)
            .Where(i => search.Length == 0
                || i.Number.Contains(search, StringComparison.OrdinalIgnoreCase)
                || i.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (i.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        InvoicesGrid.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void NewSale_Click(object sender, RoutedEventArgs e) => await OpenNewAsync(InvoiceType.Sale);
    private async void NewProforma_Click(object sender, RoutedEventArgs e) => await OpenNewAsync(InvoiceType.Sale, proforma: true);
    private async void NewPurchase_Click(object sender, RoutedEventArgs e) => await OpenNewAsync(InvoiceType.Purchase);
    private async void NewSaleReturn_Click(object sender, RoutedEventArgs e) => await OpenNewAsync(InvoiceType.SaleReturn);
    private async void NewPurchaseReturn_Click(object sender, RoutedEventArgs e) => await OpenNewAsync(InvoiceType.PurchaseReturn);

    private async Task OpenNewAsync(InvoiceType type = InvoiceType.Sale, bool proforma = false)
    {
        if (!AccessControl.Require(Permission.ManageInvoices)) return;
        var dialog = new InvoiceEditorWindow(0, type, proforma: proforma) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void View_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new InvoiceEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var invoice = _all.FirstOrDefault(x => x.Id == id);
        if (invoice is null) return;
        // Only posted invoices are editable; proformas and converted/cancelled docs open in view mode.
        var edit = invoice.Status == InvoiceStatus.Posted && AccessControl.Can(Permission.ManageInvoices);
        var dialog = new InvoiceEditorWindow(id, editMode: edit) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Settle_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageInvoices)) return;
        if (sender is not Button { Tag: int id }) return;
        var invoice = _all.FirstOrDefault(x => x.Id == id);
        if (invoice is null) return;
        if (invoice.Status != InvoiceStatus.Posted)
        {
            UiMessage.Info("فقط فاکتورهای ثبت‌شده قابل تسویه هستند.");
            return;
        }
        if (invoice.Remaining <= 0.009m)
        {
            UiMessage.Info("این فاکتور قبلاً تسویه شده است.");
            return;
        }

        var kind = invoice.Type is InvoiceType.Sale or InvoiceType.PurchaseReturn
            ? TreasuryEntryKind.Receipt
            : TreasuryEntryKind.Payment;
        var dialog = new TreasuryTransactionWindow(kind, invoice.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Related_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new RelatedRecordsWindow("invoice", id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageInvoices)) return;
        if (sender is not Button { Tag: int id }) return;
        var invoice = _all.FirstOrDefault(x => x.Id == id);
        if (invoice is null) return;
        var action = invoice.Status == InvoiceStatus.Posted ? "برگشت/ابطال" : "حذف";
        if (!UiMessage.Confirm($"فاکتور {invoice.Number} {action} شود؟")) return;
        var result = await AppServices.Invoices.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف فاکتور انجام نشد.");
            return;
        }
        UiMessage.Info(invoice.Status == InvoiceStatus.Posted ? "فاکتور برگشت داده شد." : "فاکتور حذف شد.");
        await AppServices.Audit.LogAsync(invoice.Status == InvoiceStatus.Posted ? "برگشت" : "حذف",
            "invoice", invoice.Id, $"فاکتور {invoice.Number} {action} شد.");
        await RefreshAsync();
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var invoice = await AppServices.Invoices.GetByIdAsync(id);
        if (invoice is null) return;
        var settings = await AppServices.Maintenance.GetSettingsAsync();
        var compact = string.Equals(settings.GetValueOrDefault("print_template"), "compact", StringComparison.OrdinalIgnoreCase);
        var doc = ReportDocumentBuilder.InvoiceDocument(invoice,
            companyName: settings.GetValueOrDefault("company_name"),
            phone: settings.GetValueOrDefault("company_phone"),
            economicCode: settings.GetValueOrDefault("company_economic_code"),
            address: settings.GetValueOrDefault("company_address"),
            footerNote: settings.GetValueOrDefault("invoice_footer"),
            logo: BrandingStore.Load(settings.GetValueOrDefault("company_logo")),
            compact: compact);
        new PrintPreviewWindow(doc, FaText.Digits("فاکتور " + invoice.Number)) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void InvoicesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (InvoicesGrid.SelectedItem is not Invoice invoice) return;
        var dialog = new InvoiceEditorWindow(invoice.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private Invoice? SelectedInvoice => InvoicesGrid.SelectedItem as Invoice;

    private async void ContextEdit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedInvoice is not { } inv) return;
        var dialog = new InvoiceEditorWindow(inv.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void ContextPrint_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedInvoice is not { } inv) return;
        await PrintInvoiceByIdAsync(inv.Id);
    }

    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedInvoice is not { } inv) return;
        await DeleteInvoiceByIdAsync(inv);
    }

    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task PrintInvoiceByIdAsync(int id)
    {
        var invoice = await AppServices.Invoices.GetByIdAsync(id);
        if (invoice is null) return;
        var settings = await AppServices.Maintenance.GetSettingsAsync();
        var compact = string.Equals(settings.GetValueOrDefault("print_template"), "compact", StringComparison.OrdinalIgnoreCase);
        var doc = ReportDocumentBuilder.InvoiceDocument(invoice,
            companyName: settings.GetValueOrDefault("company_name"),
            phone: settings.GetValueOrDefault("company_phone"),
            economicCode: settings.GetValueOrDefault("company_economic_code"),
            address: settings.GetValueOrDefault("company_address"),
            footerNote: settings.GetValueOrDefault("invoice_footer"),
            logo: BrandingStore.Load(settings.GetValueOrDefault("company_logo")),
            compact: compact);
        new PrintPreviewWindow(doc, FaText.Digits("فاکتور " + invoice.Number)) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async Task DeleteInvoiceByIdAsync(Invoice invoice)
    {
        if (!AccessControl.Require(Permission.ManageInvoices)) return;
        var action = invoice.Status == InvoiceStatus.Posted ? "لغو/برگشت" : "حذف";
        if (!UiMessage.Confirm($"فاکتور {invoice.Number} {action} شود؟")) return;
        var result = await AppServices.Invoices.DeleteAsync(invoice.Id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "عملیات ناموفق بود.");
            return;
        }
        UiMessage.Info(invoice.Status == InvoiceStatus.Posted ? "فاکتور برگشت داده شد." : "فاکتور حذف شد.");
        await AppServices.Audit.LogAsync(invoice.Status == InvoiceStatus.Posted ? "برگشت" : "حذف",
            "invoice", invoice.Id, $"فاکتور {invoice.Number} {action} شد.");
        await RefreshAsync();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private async void Recurring_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageInvoices)) return;
        var dialog = new RecurringInvoicesWindow { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
        await RefreshAsync();
    }

    private async void Recur_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageInvoices)) return;
        if (sender is not Button { Tag: int id }) return;
        var invoice = _all.FirstOrDefault(x => x.Id == id);
        if (invoice is null) return;
        if (invoice.Status != InvoiceStatus.Posted || invoice.IsReturn)
        {
            UiMessage.Info("فقط فاکتور فروش یا خرید ثبت‌شده (غیربرگشتی) را می‌توان تکرارشونده کرد.");
            return;
        }
        if (!UiMessage.Confirm($"از فاکتور {invoice.Number} یک الگوی تکرارشونده ماهانه ساخته شود؟\nاجرای بعدی: یک ماه بعد از امروز")) return;
        var result = await AppServices.Recurring.CreateFromInvoiceAsync(id, intervalMonths: 1);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "ساخت الگوی تکرارشونده ناموفق بود.");
            return;
        }
        await AppServices.Audit.LogAsync("ایجاد", "recurring_invoice", result.Value,
            $"الگوی تکرارشونده از فاکتور {invoice.Number} ساخته شد.");
        UiMessage.Info("الگوی تکرارشونده ساخته شد. از دکمه «تکرارشونده‌ها» می‌توانید دوره و تاریخ اجرا را تغییر دهید.");
        await RefreshAsync();
    }
}
