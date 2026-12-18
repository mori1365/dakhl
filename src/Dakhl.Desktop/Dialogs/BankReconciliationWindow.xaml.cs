using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class BankReconciliationWindow : Window
{
    private List<BankAccount> _banks = new();
    private List<CashTransaction> _rows = new();

    public BankReconciliationWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadBanksAsync();
    }

    private async Task LoadBanksAsync()
    {
        try
        {
            _banks = await AppServices.Treasury.GetBanksAsync();
            BankCombo.ItemsSource = _banks;
            BankCombo.DisplayMemberPath = nameof(BankAccount.Name);
            BankCombo.SelectedValuePath = nameof(BankAccount.Id);
            if (_banks.Count > 0) BankCombo.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری حساب‌های بانکی ناموفق بود:\n" + ex.Message);
        }
    }

    private async void BankCombo_Changed(object sender, SelectionChangedEventArgs e)
    {
        await LoadTransactionsAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadTransactionsAsync();

    private async Task LoadTransactionsAsync()
    {
        if (BankCombo.SelectedItem is not BankAccount bank) return;
        try
        {
            // Reload bank balance fresh
            _banks = await AppServices.Treasury.GetBanksAsync();
            bank = _banks.FirstOrDefault(x => x.Id == bank.Id) ?? bank;

            var all = await AppServices.Treasury.GetTransactionsAsync();
            _rows = all.Where(x => x.BankAccountId == bank.Id || x.CounterBankAccountId == bank.Id)
                       .OrderByDescending(x => x.TransactionDate)
                       .ThenByDescending(x => x.Id)
                       .ToList();

            TxGrid.ItemsSource = _rows;
            SystemBalanceText.Text = UiFormat.MoneyWithUnit(bank.Balance);
            ListTitle.Text = FaText.Digits($"تراکنش‌های حساب: {bank.BankName} — {bank.Name}");

            Recalculate();
            StatusText.Text = $"{UiFormat.Number(_rows.Count)} تراکنش | تطبیق‌شده: {UiFormat.Number(_rows.Count(x => x.IsReconciled))}";
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری تراکنش‌ها ناموفق بود:\n" + ex.Message);
        }
    }

    private void StatementBalanceBox_TextChanged(object sender, TextChangedEventArgs e) => Recalculate();

    private void Recalculate()
    {
        if (BankCombo.SelectedItem is not BankAccount selected) return;
        var bank = _banks.FirstOrDefault(x => x.Id == selected.Id) ?? selected;

        // Reconciled/unreconciled from the bank's perspective.
        decimal signed(CashTransaction tx)
        {
            // Direct movement on this bank account:
            if (tx.BankAccountId == bank.Id)
            {
                return tx.Type switch
                {
                    CashTransactionType.Receipt or CashTransactionType.Deposit => tx.Amount,
                    CashTransactionType.Payment or CashTransactionType.Withdrawal => -tx.Amount,
                    CashTransactionType.Transfer => -tx.Amount, // transfer out from source bank (when source is this bank)
                    _ => 0m
                };
            }
            // Counter side (transfer destination)
            if (tx.CounterBankAccountId == bank.Id && tx.Type == CashTransactionType.Transfer)
                return tx.Amount;
            return 0m;
        }

        var reconciled = _rows.Where(x => x.IsReconciled).Sum(signed);
        var unreconciled = _rows.Where(x => !x.IsReconciled).Sum(signed);
        ReconciledText.Text = UiFormat.MoneyWithUnit(reconciled);
        UnreconciledText.Text = UiFormat.MoneyWithUnit(unreconciled);

        var raw = StatementBalanceBox.Text;
        if (!string.IsNullOrWhiteSpace(raw) && decimal.TryParse(Dakhl.Domain.FaText.NormalizeDigits(raw)
                .Replace(",", "").Replace("٬", "").Replace("،", "").Replace("٫", ".").Replace(" ", ""),
                System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var statementBalance))
        {
            var diff = bank.Balance - statementBalance;
            DifferenceText.Text = UiFormat.MoneyWithUnit(diff);
            HintText.Text = Math.Abs(diff) < 0.01m
                ? "مانده سیستم و صورت‌حساب هم‌خوان است."
                : $"اختلاف {UiFormat.MoneyWithUnit(Math.Abs(diff))} {(diff > 0 ? "(مانده سیستم بیشتر است)" : "(مانده صورت‌حساب بیشتر است)")}";
        }
        else
        {
            DifferenceText.Text = "—";
            HintText.Text = "مانده صورت‌حساب را وارد کنید تا اختلاف با مانده سیستم نمایش داده شود.";
        }
    }

    private async void ReconcileSelected_Click(object sender, RoutedEventArgs e) => await SetSelectedAsync(true);
    private async void UnreconcileSelected_Click(object sender, RoutedEventArgs e) => await SetSelectedAsync(false);

    private async Task SetSelectedAsync(bool reconciled)
    {
        if (TxGrid.SelectedItem is not CashTransaction tx)
        {
            UiMessage.Info("یک تراکنش را انتخاب کنید.");
            return;
        }
        var result = await AppServices.Treasury.SetTransactionReconciledAsync(tx.Id, reconciled);
        if (!result.Success) { UiMessage.Error(result.Error ?? "عملیات ناموفق بود."); return; }
        await AppServices.Audit.LogAsync(reconciled ? "تطبیق" : "لغو تطبیق", "cash_transaction", tx.Id,
            $"تراکنش {tx.Number} {(reconciled ? "تطبیق شد" : "از تطبیق خارج شد")}.");
        await LoadTransactionsAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
