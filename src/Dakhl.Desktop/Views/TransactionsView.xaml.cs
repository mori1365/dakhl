using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Views;

public partial class TransactionsView : UserControl, IRefreshablePage
{
    private List<CashTransaction> _all = new();

    public TransactionsView()
    {
        InitializeComponent();
        ResetToCurrentMonth();
    }

    private void ResetToCurrentMonth()
    {
        var today = DateTime.Today;
        FromDatePicker.SelectedDate = PersianDateUtil.StartOfMonth(today);
        ToDatePicker.SelectedDate = today;
    }

    public async Task RefreshAsync()
    {
        try
        {
            _all = await AppServices.Treasury.GetTransactionsAsync();
            ApplyFilter();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری تراکنش‌ها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void UpdateSummary(IEnumerable<CashTransaction> source)
    {
        var list = source.ToList();
        var receipts = list.Where(t => t.Type is CashTransactionType.Receipt or CashTransactionType.Deposit).Sum(t => t.Amount);
        var payments = list.Where(t => t.Type is CashTransactionType.Payment or CashTransactionType.Withdrawal).Sum(t => t.Amount);
        ReceiptTotalText.Text = UiFormat.Money(receipts);
        PaymentTotalText.Text = UiFormat.Money(payments);
        NetText.Text = UiFormat.Money(receipts - payments);
        NetText.Foreground = (System.Windows.Media.Brush)FindResource(receipts - payments >= 0 ? "SuccessBrush" : "DangerBrush");
        CountText.Text = UiFormat.Number(list.Count);
    }

    private void ApplyFilter()
    {
        if (TransactionsGrid is null || EmptyPanel is null) return;

        var search = FaText.NormalizeDigits(Search.Text?.Trim() ?? "");
        var type = TypeFilter.SelectedItem is ComboBoxItem { Tag: string tt } && int.TryParse(tt, out var t) ? t : 0;
        var from = FromDatePicker.SelectedDate?.Date;
        var to = ToDatePicker.SelectedDate?.Date;

        var filtered = _all
            .Where(x => type == 0 || (int)x.Type == type)
            .Where(x => from is null || x.TransactionDate.Date >= from)
            .Where(x => to is null || x.TransactionDate.Date <= to)
            .Where(x => search.Length == 0
                || (x.Number?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (x.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (x.Reference?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (x.PartyName?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        TransactionsGrid.ItemsSource = filtered;
        UpdateSummary(filtered);
        FilterCountText.Text = $"نمایش {UiFormat.Number(filtered.Count)} از {UiFormat.Number(_all.Count)} تراکنش";
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
    private void Date_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private void ClearFilters_Click(object sender, RoutedEventArgs e)
    {
        Search.Text = "";
        TypeFilter.SelectedIndex = 0;
        ResetToCurrentMonth();
        ApplyFilter();
    }

    private void RangePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string preset }) return;
        var today = DateTime.Today;
        switch (preset)
        {
            case "month":
                FromDatePicker.SelectedDate = PersianDateUtil.StartOfMonth(today);
                ToDatePicker.SelectedDate = today;
                break;
            case "prevMonth":
                var previous = PersianDateUtil.AddMonths(today, -1);
                FromDatePicker.SelectedDate = PersianDateUtil.StartOfMonth(previous);
                ToDatePicker.SelectedDate = PersianDateUtil.EndOfMonth(previous);
                break;
            case "3months":
                FromDatePicker.SelectedDate = PersianDateUtil.AddMonths(PersianDateUtil.StartOfMonth(today), -2);
                ToDatePicker.SelectedDate = today;
                break;
            case "year":
                FromDatePicker.SelectedDate = PersianDateUtil.StartOfYear(today);
                ToDatePicker.SelectedDate = today;
                break;
            case "all":
                FromDatePicker.SelectedDate = null;
                ToDatePicker.SelectedDate = null;
                break;
            default:
                return;
        }
        ApplyFilter();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task OpenDialog(Window dialog)
    {
        dialog.Owner = Window.GetWindow(this);
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Receipt_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryTransactionWindow(TreasuryEntryKind.Receipt));

    private async void Payment_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryTransactionWindow(TreasuryEntryKind.Payment));

    private async void Expense_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryTransactionWindow(TreasuryEntryKind.Expense));

    private async void Transfer_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TransferWindow());

    private void Related_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new RelatedRecordsWindow("transaction", id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var transaction = _all.FirstOrDefault(x => x.Id == id);
        if (transaction is null) return;
        await OpenDialog(new TreasuryTransactionWindow(transaction));
    }

    private CashTransaction? SelectedTx => TransactionsGrid.SelectedItem as CashTransaction;
    private async void ContextReconcile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTx is not { } tx) return;
        var next = !tx.IsReconciled;
        var result = await AppServices.Treasury.SetTransactionReconciledAsync(tx.Id, next);
        if (!result.Success) { UiMessage.Error(result.Error ?? "تغییر وضعیت تطبیق ناموفق بود."); return; }
        await AppServices.Audit.LogAsync(next ? "تطبیق" : "لغو تطبیق", "cash_transaction", tx.Id,
            $"تراکنش {tx.Number} {(next ? "تطبیق شد" : "از تطبیق خارج شد")}.");
        await RefreshAsync();
    }    private async void ContextPrint_Click(object sender, RoutedEventArgs e) => await PrintReceiptAsync(false);
    private async void ContextPrintCompact_Click(object sender, RoutedEventArgs e) => await PrintReceiptAsync(true);

    private async Task PrintReceiptAsync(bool compact)
    {
        if (SelectedTx is not { } tx) return;
        var settings = await AppServices.Maintenance.GetSettingsAsync();
        var doc = ReportDocumentBuilder.TransactionReceipt(tx,
            companyName: settings.GetValueOrDefault("company_name"),
            phone: settings.GetValueOrDefault("company_phone"),
            address: settings.GetValueOrDefault("company_address"),
            logo: BrandingStore.Load(settings.GetValueOrDefault("company_logo")),
            compact: compact);
        new PrintPreviewWindow(doc, FaText.Digits("رسید " + tx.Number)) { Owner = Window.GetWindow(this) }.ShowDialog();
    }    private async void ContextEdit_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTx is not { } tx) return;
        await OpenDialog(new TreasuryTransactionWindow(tx));
    }
    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedTx is not { } tx) return;
        if (!UiMessage.Confirm($"تراکنش {tx.Number} حذف شود؟")) return;
        var result = await AppServices.Treasury.DeleteTransactionAsync(tx.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف ناموفق بود."); return; }
        UiMessage.Info("تراکنش حذف شد.");
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var transaction = _all.FirstOrDefault(x => x.Id == id);
        if (transaction is null || !UiMessage.Confirm($"تراکنش {transaction.Number} حذف شود؟")) return;
        var result = await AppServices.Treasury.DeleteTransactionAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف تراکنش انجام نشد.");
            return;
        }
        UiMessage.Info("تراکنش حذف شد.");
        await RefreshAsync();
    }
}
