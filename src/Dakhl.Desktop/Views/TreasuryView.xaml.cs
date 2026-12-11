using System.Windows;
using System.Windows.Controls;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Views;

public partial class TreasuryView : UserControl, IRefreshablePage
{
    public TreasuryView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        try
        {
            var banks = await AppServices.Treasury.GetBanksAsync();
            var cashboxes = await AppServices.Treasury.GetCashboxesAsync();
            var balances = await AppServices.Treasury.GetBalancesAsync();
            var transactions = await AppServices.Treasury.GetTransactionsAsync();

            BanksList.ItemsSource = banks;
            CashboxesList.ItemsSource = cashboxes;
            BankCountText.Text = UiFormat.Number(banks.Count(b => b.IsActive));
            CashboxCountText.Text = UiFormat.Number(cashboxes.Count(c => c.IsActive));
            BanksEmpty.Visibility = banks.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CashboxesEmpty.Visibility = cashboxes.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            CashTotalText.Text = UiFormat.MoneyWithUnit(balances.CashTotal);
            BankTotalText.Text = UiFormat.MoneyWithUnit(balances.BankTotal);
            TotalText.Text = UiFormat.MoneyWithUnit(balances.Total);

            TransactionsGrid.ItemsSource = transactions.Take(8).ToList();
            TransactionsEmptyPanel.Visibility = transactions.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات خزانه با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task<bool> OpenDialog(Window dialog)
    {
        dialog.Owner = Window.GetWindow(this);
        if (dialog.ShowDialog() != true) return false;
        await RefreshAsync();
        return true;
    }

    private void Reconcile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new BankReconciliationWindow { Owner = Window.GetWindow(this) };
        dialog.ShowDialog();
        _ = RefreshAsync();
    }
    private async void NewBank_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryAccountEditorWindow(true));

    private async void NewCashbox_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryAccountEditorWindow(false));

    private void Statement_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int accountId } || accountId <= 0) return;
        new LedgerWindow(accountId) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void EditBank_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int id }) await OpenDialog(new TreasuryAccountEditorWindow(true, id));
    }

    private async void EditCashbox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: int id }) await OpenDialog(new TreasuryAccountEditorWindow(false, id));
    }

    private async void DeleteBank_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id } || !UiMessage.Confirm("این حساب بانکی حذف شود؟")) return;
        var result = await AppServices.Treasury.DeleteBankAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف حساب بانکی انجام نشد.");
            return;
        }
        UiMessage.Info("حساب بانکی حذف شد.");
        await RefreshAsync();
    }

    private async void DeleteCashbox_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id } || !UiMessage.Confirm("این صندوق حذف شود؟")) return;
        var result = await AppServices.Treasury.DeleteCashboxAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف صندوق انجام نشد.");
            return;
        }
        UiMessage.Info("صندوق حذف شد.");
        await RefreshAsync();
    }

    private async void Receipt_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryTransactionWindow(TreasuryEntryKind.Receipt));

    private async void Payment_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryTransactionWindow(TreasuryEntryKind.Payment));

    private async void Expense_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TreasuryTransactionWindow(TreasuryEntryKind.Expense));

    private async void Transfer_Click(object sender, RoutedEventArgs e) =>
        await OpenDialog(new TransferWindow());

    private void ViewAllTransactions_Click(object sender, RoutedEventArgs e) =>
        AppServices.Navigate("transactions");

    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
}
