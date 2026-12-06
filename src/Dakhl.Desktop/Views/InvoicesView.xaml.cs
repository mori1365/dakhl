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
        SalesTotalText.Text = UiFormat.Money(_all.Where(i => i.Type == InvoiceType.Sale && i.Status == InvoiceStatus.Posted).Sum(i => i.Total));
        PurchaseTotalText.Text = UiFormat.Money(_all.Where(i => i.Type == InvoiceType.Purchase && i.Status == InvoiceStatus.Posted).Sum(i => i.Total));
        RemainingText.Text = UiFormat.Money(_all.Where(i => i.Status == InvoiceStatus.Posted && i.Type == InvoiceType.Sale).Sum(i => i.Remaining));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (InvoicesGrid is null || EmptyPanel is null) return;

        var search = Search.Text?.Trim() ?? "";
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
    private async void NewPurchase_Click(object sender, RoutedEventArgs e) => await OpenNewAsync(InvoiceType.Purchase);

    private async Task OpenNewAsync(InvoiceType type = InvoiceType.Sale)
    {
        var dialog = new InvoiceEditorWindow(0, type) { Owner = Window.GetWindow(this) };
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
        var dialog = new InvoiceEditWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Related_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new RelatedRecordsWindow("invoice", id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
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
        await RefreshAsync();
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var invoice = await AppServices.Invoices.GetByIdAsync(id);
        if (invoice is null) return;
        var settings = await AppServices.Maintenance.GetSettingsAsync();
        var doc = ReportDocumentBuilder.InvoiceDocument(invoice,
            companyName: settings.GetValueOrDefault("company_name"),
            phone: settings.GetValueOrDefault("company_phone"),
            economicCode: settings.GetValueOrDefault("company_economic_code"),
            address: settings.GetValueOrDefault("company_address"),
            footerNote: settings.GetValueOrDefault("invoice_footer"));
        new PrintPreviewWindow(doc, "فاکتور " + invoice.Number) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void InvoicesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (InvoicesGrid.SelectedItem is not Invoice invoice) return;
        var dialog = new InvoiceEditorWindow(invoice.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
}
