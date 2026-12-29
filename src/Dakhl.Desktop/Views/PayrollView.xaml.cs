using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class PayrollView : UserControl, IRefreshablePage
{
    private List<PayrollEntry> _all = new();

    public PayrollView()
    {
        InitializeComponent();
        var today = DateTime.Today;
        FromPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
        ToPicker.SelectedDate = today;
    }

    public async Task RefreshAsync()
    {
        try
        {
            _all = await AppServices.Payroll.GetAllAsync(FromPicker.SelectedDate, ToPicker.SelectedDate);
            CountText.Text = UiFormat.Number(_all.Count);
            GrossText.Text = UiFormat.Money(_all.Sum(x => x.Gross));
            NetText.Text = UiFormat.Money(_all.Sum(x => x.Net));
            ApplyFilter();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری فیش‌های حقوق ناموفق بود:\n" + ex.Message);
        }
    }

    private void ApplyFilter()
    {
        if (PayrollGrid is null || EmptyPanel is null) return;
        var search = Search.Text?.Trim() ?? "";
        var filtered = _all
            .Where(x => search.Length == 0
                || x.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (x.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        PayrollGrid.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private PayrollEntry? SelectedPayroll => PayrollGrid.SelectedItem as PayrollEntry;
    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPayroll is not { } entry) return;
        if (!UiMessage.Confirm($"فیش حقوق {entry.PartyName} حذف شود؟\nسند حسابداری مرتبط هم برگشت می‌خورد.")) return;
        var result = await AppServices.Payroll.DeleteAsync(entry.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف فیش ناموفق بود."); return; }
        await AppServices.Audit.LogAsync("حذف", "payroll", entry.Id, $"فیش حقوق {entry.PartyName} حذف شد.");
        UiMessage.Info("فیش حقوق حذف شد.");
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private async void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        await RefreshAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private void PrintSlip_Click(object sender, RoutedEventArgs e)
    {
        var entry = SelectedPayroll ?? PayrollGrid.SelectedItem as PayrollEntry;
        if (entry is null)
        {
            UiMessage.Info("یک ردیف حقوق را انتخاب کنید.");
            return;
        }
        var doc = ReportDocumentBuilder.PayrollSlip(entry);
        new PrintPreviewWindow(doc, $"فیش حقوقی {entry.PartyName}").ShowDialog();
    }

    private void InsuranceReport_Click(object sender, RoutedEventArgs e)
    {
        var items = (PayrollGrid.ItemsSource as IEnumerable<PayrollEntry>)?.ToList() ?? _all;
        if (items.Count == 0)
        {
            UiMessage.Info("داده‌ای برای گزارش وجود ندارد.");
            return;
        }
        var from = FromPicker.SelectedDate;
        var to = ToPicker.SelectedDate;
        var doc = ReportDocumentBuilder.PayrollInsuranceReport(items, from, to);
        new PrintPreviewWindow(doc, "گزارش بیمه حقوق و دستمزد").ShowDialog();
    }

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new PayrollEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Journal_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var entry = _all.FirstOrDefault(x => x.Id == id);
        if (entry?.JournalEntryId is int journalId && journalId > 0)
            new JournalViewWindow(journalId) { Owner = Window.GetWindow(this) }.ShowDialog();
        else
            UiMessage.Info("برای این فیش سند حسابداری ثبت نشده است.");
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var entry = _all.FirstOrDefault(x => x.Id == id);
        if (entry is null) return;
        if (!UiMessage.Confirm(
                $"فیش حقوق «{entry.PartyName}» به مبلغ خالص {UiFormat.Money(entry.Net)} حذف شود؟\n" +
                "سند حسابداری مربوط نیز برگشت داده می‌شود."))
            return;

        var result = await AppServices.Payroll.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف فیش حقوق انجام نشد.");
            return;
        }
        await AppServices.Audit.LogAsync("حذف", "payroll", id,
            $"فیش حقوق «{entry.PartyName}» حذف شد.");
        UiMessage.Info("فیش حقوق و سند آن برگشت داده شد.");
        await RefreshAsync();
    }
}
