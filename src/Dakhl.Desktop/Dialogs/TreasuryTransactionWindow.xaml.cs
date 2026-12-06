using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public enum TreasuryEntryKind
{
    Receipt,
    Payment,
    Expense
}

public partial class TreasuryTransactionWindow : Window
{
    private readonly TreasuryEntryKind _kind;
    private CashTransaction? _existing;

    public TreasuryTransactionWindow(TreasuryEntryKind kind)
    {
        InitializeComponent();
        _kind = kind;
        DatePicker.SelectedDate = DateTime.Today;
        PartyPanel.Visibility = kind == TreasuryEntryKind.Expense ? Visibility.Collapsed : Visibility.Visible;
        ExpenseAccountPanel.Visibility = kind == TreasuryEntryKind.Expense ? Visibility.Visible : Visibility.Collapsed;
        if (kind == TreasuryEntryKind.Receipt)
        {
            TitleText.Text = "ثبت دریافت";
            SubtitleText.Text = "دریافت نقدی یا بانکی از طرف حساب را ثبت کنید";
            SaveLabel.Text = "ثبت دریافت";
            InfoText.Text = "با ثبت دریافت، حساب صندوق یا بانک بدهکار و حساب طرف حساب بستانکار می‌شود.";
            SaveButton.Background = (System.Windows.Media.Brush)FindResource("SuccessBrush");
        }
        else if (kind == TreasuryEntryKind.Payment)
        {
            TitleText.Text = "ثبت پرداخت";
            SubtitleText.Text = "پرداخت نقدی یا بانکی به طرف حساب را ثبت کنید";
            SaveLabel.Text = "ثبت پرداخت";
            InfoText.Text = "با ثبت پرداخت، حساب طرف حساب بدهکار و حساب صندوق یا بانک بستانکار می‌شود.";
            SaveButton.Background = (System.Windows.Media.Brush)FindResource("DangerBrush");
        }
        else
        {
            TitleText.Text = "ثبت هزینه";
            SubtitleText.Text = "هزینه پرداخت‌شده از صندوق یا بانک را ثبت کنید";
            SaveLabel.Text = "ثبت هزینه";
            DescriptionLabel.Text = "شرح هزینه *";
            InfoText.Text = "با ثبت هزینه، حساب هزینه بدهکار و حساب صندوق یا بانک بستانکار می‌شود.";
            SaveButton.Background = (System.Windows.Media.Brush)FindResource("WarningBrush");
        }
        Loaded += async (_, _) => await LoadAsync();
    }

    public TreasuryTransactionWindow(CashTransaction existing)
        : this(existing.Type == CashTransactionType.Receipt ? TreasuryEntryKind.Receipt : TreasuryEntryKind.Payment)
    {
        _existing = existing;
        TitleText.Text = "ویرایش " + (existing.Type == CashTransactionType.Receipt ? "دریافت" : "پرداخت");
        SubtitleText.Text = "اطلاعات تراکنش دستی را اصلاح کنید";
        SaveLabel.Text = "ذخیره تغییرات";
        DatePicker.SelectedDate = existing.TransactionDate;
        AmountBox.Text = UiFormat.Money(existing.Amount);
        DescriptionBox.Text = existing.Description ?? "";
        ReferenceBox.Text = existing.Reference ?? "";
    }

    private async Task LoadAsync()
    {
        try
        {
            var cashboxes = await AppServices.Treasury.GetCashboxesAsync();
            var banks = await AppServices.Treasury.GetBanksAsync();
            var options = cashboxes.Where(c => c.IsActive)
                .Select(c => new TreasuryOption { Key = "cashbox:" + c.Id, Kind = "cashbox", Id = c.Id, Display = $"صندوق — {c.Name}" })
                .Concat(banks.Where(b => b.IsActive)
                    .Select(b => new TreasuryOption { Key = "bank:" + b.Id, Kind = "bank", Id = b.Id, Display = $"بانک — {b.Name} ({b.BankName})" }))
                .ToList();
            AccountCombo.ItemsSource = options;
            if (_existing is not null)
                AccountCombo.SelectedValue = _existing.CashboxId is int cid ? "cashbox:" + cid :
                    _existing.BankAccountId is int bid ? "bank:" + bid : null;
            else if (options.Count > 0) AccountCombo.SelectedIndex = 0;

            if (_kind == TreasuryEntryKind.Expense)
            {
                var accounts = await AppServices.Accounts.GetAllAsync();
                ExpenseAccountCombo.ItemsSource = accounts.Where(a => a.IsPostable && a.IsActive && a.Type == AccountType.Expense)
                    .OrderBy(a => a.Code)
                    .Select(a => new AccountOption { Id = a.Id, Code = a.Code, Name = a.Name, Display = $"{a.Code} — {a.Name}" })
                    .ToList();
                if (ExpenseAccountCombo.Items.Count > 0) ExpenseAccountCombo.SelectedIndex = 0;
            }
            else
            {
                var parties = await AppServices.Parties.GetAllAsync();
                PartyCombo.ItemsSource = parties.Where(p => p.IsActive && p.Type != PartyType.Employee && p.Type != PartyType.Shareholder)
                    .Select(p => new PartyOption { Id = p.Id, Name = p.Name, Display = $"{p.Name} — {p.TypeName}" })
                    .ToList();
                if (_existing?.PartyId is int partyId) PartyCombo.SelectedValue = partyId;
            }
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var amount = UiFormat.ParseAmount(AmountBox.Text);
        if (amount <= 0)
        {
            UiMessage.Error("مبلغ باید بزرگ‌تر از صفر باشد.");
            return;
        }
        if (AccountCombo.SelectedValue is not string accountKey)
        {
            UiMessage.Error("صندوق یا حساب بانکی را انتخاب کنید.");
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ تراکنش را انتخاب کنید.");
            return;
        }
        var description = DescriptionBox.Text.Trim();
        if (_kind != TreasuryEntryKind.Expense && string.IsNullOrWhiteSpace(description))
        {
            UiMessage.Error("شرح تراکنش را وارد کنید.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            if (_kind == TreasuryEntryKind.Expense)
            {
                if (ExpenseAccountCombo.SelectedValue is not int expenseAccountId)
                {
                    UiMessage.Error("حساب هزینه را انتخاب کنید.");
                    return;
                }
                var (cashboxId, bankId) = ParseAccount(accountKey);
                var expense = await AppServices.Treasury.CreateExpenseAsync(expenseAccountId, cashboxId, bankId, amount, date, description);
                if (!expense.Success)
                {
                    UiMessage.Error(expense.Error ?? "ثبت هزینه انجام نشد.");
                    return;
                }
                UiMessage.Info("هزینه با موفقیت ثبت شد.", "ثبت هزینه");
            }
            else
            {
                if (PartyCombo.SelectedValue is not int partyId || partyId <= 0)
                {
                    UiMessage.Error("طرف حساب را انتخاب کنید.");
                    return;
                }
                var (cashboxId, bankId) = ParseAccount(accountKey);
                var transaction = new CashTransaction
                {
                    Id = _existing?.Id ?? 0,
                    Type = _kind == TreasuryEntryKind.Receipt ? CashTransactionType.Receipt : CashTransactionType.Payment,
                    TransactionDate = date,
                    PartyId = partyId,
                    CashboxId = cashboxId,
                    BankAccountId = bankId,
                    Method = cashboxId is not null ? PaymentMethod.Cash : PaymentMethod.Bank,
                    Amount = amount,
                    Description = description,
                    Reference = string.IsNullOrWhiteSpace(ReferenceBox.Text) ? null : ReferenceBox.Text.Trim()
                };
                var result = _existing is not null
                    ? await AppServices.Treasury.UpdateManualAsync(transaction)
                    : await AppServices.Treasury.CreateManualAsync(transaction);
                if (!result.Success)
                {
                    UiMessage.Error(result.Error ?? (_existing is not null ? "ویرایش تراکنش انجام نشد." : "ثبت تراکنش انجام نشد."));
                    return;
                }
                UiMessage.Info(_existing is not null ? "تغییرات تراکنش ذخیره شد." :
                    (_kind == TreasuryEntryKind.Receipt ? "دریافت با موفقیت ثبت شد." : "پرداخت با موفقیت ثبت شد."));
            }
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت تراکنش با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private static (int? cashboxId, int? bankId) ParseAccount(string key)
    {
        var parts = key.Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[1], out var id)) return (null, null);
        return parts[0] == "cashbox" ? (id, null) : (null, id);
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
