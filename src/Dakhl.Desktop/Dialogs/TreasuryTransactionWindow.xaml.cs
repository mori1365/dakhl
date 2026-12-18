using System.Windows;
using System.Windows.Controls;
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
    private readonly int? _prefillInvoiceId;
    private CashTransaction? _existing;
    private List<Invoice> _allInvoices = new();
    private bool _suppressPartyChange;

    public TreasuryTransactionWindow(TreasuryEntryKind kind, int? invoiceId = null)
    {
        InitializeComponent();
        _kind = kind;
        _prefillInvoiceId = invoiceId;
        DatePicker.SelectedDate = DateTime.Today;
        PartyPanel.Visibility = kind == TreasuryEntryKind.Expense ? Visibility.Collapsed : Visibility.Visible;
        InvoicePanel.Visibility = kind == TreasuryEntryKind.Expense ? Visibility.Collapsed : Visibility.Visible;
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
        InvoicePanel.Visibility = Visibility.Collapsed;
        TitleText.Text = "ویرایش " + (existing.Type == CashTransactionType.Receipt ? "دریافت" : "پرداخت");
        SubtitleText.Text = "اطلاعات تراکنش دستی را اصلاح کنید";
        SaveLabel.Text = "ذخیره تغییرات";
        DatePicker.SelectedDate = existing.TransactionDate;
        AmountBox.Text = UiFormat.Money(existing.Amount);
        DescriptionBox.Text = FaText.Digits(existing.Description ?? "");
        ReferenceBox.Text = FaText.Digits(existing.Reference ?? "");
    }

    private async Task LoadAsync()
    {
        try
        {
            var cashboxes = await AppServices.Treasury.GetCashboxesAsync();
            var banks = await AppServices.Treasury.GetBanksAsync();
            var options = cashboxes.Where(c => c.IsActive)
                .Select(c => TreasuryOption.ForCashbox(c))
                .Concat(banks.Where(b => b.IsActive)
                    .Select(b => TreasuryOption.ForBank(b)))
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
                    .Select(a => new AccountOption { Id = a.Id, Code = a.Code, Name = a.Name, Display = FaText.Digits($"{a.Code} — {a.Name}") })
                    .ToList();
                if (ExpenseAccountCombo.Items.Count > 0) ExpenseAccountCombo.SelectedIndex = 0;
            }
            else
            {
                var parties = await AppServices.Parties.GetAllAsync();
                PartyCombo.ItemsSource = parties.Where(p => p.IsActive && p.Type != PartyType.Employee && p.Type != PartyType.Shareholder)
                    .Select(p => new PartyOption { Id = p.Id, Name = p.Name, Display = FaText.Digits($"{p.Name} — {p.TypeName}") })
                    .ToList();
                _allInvoices = await AppServices.Invoices.GetAllAsync();

                if (_existing?.PartyId is int partyId)
                {
                    _suppressPartyChange = true;
                    PartyCombo.SelectedValue = partyId;
                    _suppressPartyChange = false;
                    await LoadInvoiceOptionsAsync(partyId, null);
                }
                else if (_prefillInvoiceId is int prefillId)
                {
                    var target = _allInvoices.FirstOrDefault(i => i.Id == prefillId);
                    if (target is not null)
                    {
                        _suppressPartyChange = true;
                        PartyCombo.SelectedValue = target.PartyId;
                        _suppressPartyChange = false;
                        await LoadInvoiceOptionsAsync(target.PartyId, prefillId);
                        AmountBox.Text = UiFormat.Money(target.Remaining);
                        if (string.IsNullOrWhiteSpace(DescriptionBox.Text))
                            DescriptionBox.Text = FaText.Digits((target.IsReturn ? "تسویه برگشت " : "تسویه ") + target.Number);
                    }
                }
            }
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void PartyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _suppressPartyChange) return;
        if (PartyCombo.SelectedValue is int partyId && partyId > 0)
            await LoadInvoiceOptionsAsync(partyId, null);
        else
            InvoiceCombo.ItemsSource = null;
    }

    private async Task LoadInvoiceOptionsAsync(int partyId, int? selectedInvoiceId)
    {
        if (_allInvoices.Count == 0)
            _allInvoices = await AppServices.Invoices.GetAllAsync();

        var receipt = _kind == TreasuryEntryKind.Receipt;
        var options = new List<InvoiceOption>
        {
            new() { Id = 0, Display = "— بدون فاکتور —" }
        };
        options.AddRange(_allInvoices
            .Where(i => i.PartyId == partyId && i.Status == InvoiceStatus.Posted && i.Remaining > 0.009m)
            .Where(i => receipt
                ? i.Type is InvoiceType.Sale or InvoiceType.PurchaseReturn
                : i.Type is InvoiceType.Purchase or InvoiceType.SaleReturn)
            .OrderBy(i => i.InvoiceDate)
            .ThenBy(i => i.Id)
            .Select(i => new InvoiceOption
            {
                Id = i.Id,
                Display = FaText.Digits($"{i.Number} — {i.TypeName} — مانده {UiFormat.Money(i.Remaining)}"),
                Remaining = i.Remaining,
                Number = i.Number
            }));

        InvoiceCombo.ItemsSource = options;
        InvoiceCombo.SelectedValue = selectedInvoiceId is > 0 &&
                                     options.Any(o => o.Id == selectedInvoiceId.Value)
            ? selectedInvoiceId.Value
            : 0;
    }

    private void InvoiceCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (InvoiceCombo.SelectedItem is not InvoiceOption { Id: > 0 } option) return;
        if (UiFormat.ParseAmount(AmountBox.Text) <= 0)
            AmountBox.Text = UiFormat.Money(option.Remaining);
        if (string.IsNullOrWhiteSpace(DescriptionBox.Text))
            DescriptionBox.Text = FaText.Digits((_kind == TreasuryEntryKind.Receipt ? "دریافت بابت فاکتور " : "پرداخت بابت فاکتور ") + option.Number);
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
        var description = FaText.NormalizeDigits(DescriptionBox.Text).Trim();
        var selectedInvoiceId = InvoiceCombo.SelectedValue is int invoiceValue && invoiceValue > 0
            ? invoiceValue : (int?)null;
        if (_kind != TreasuryEntryKind.Expense && string.IsNullOrWhiteSpace(description) && selectedInvoiceId is null)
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
                    InvoiceId = selectedInvoiceId,
                    CashboxId = cashboxId,
                    BankAccountId = bankId,
                    Method = cashboxId is not null ? PaymentMethod.Cash : PaymentMethod.Bank,
                    Amount = amount,
                    Description = description,
                    Reference = string.IsNullOrWhiteSpace(ReferenceBox.Text) ? null : FaText.NormalizeDigits(ReferenceBox.Text).Trim()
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
                await AppServices.Audit.LogAsync(_existing is not null ? "ویرایش" : "ایجاد", "transaction",
                    transaction.Id, FaText.Digits($"تراکنش «{description}» ذخیره شد."));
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

public sealed class InvoiceOption
{
    public int Id { get; set; }
    public string Display { get; set; } = "";
    public string Number { get; set; } = "";
    public decimal Remaining { get; set; }
    public override string ToString() => Display;
}
