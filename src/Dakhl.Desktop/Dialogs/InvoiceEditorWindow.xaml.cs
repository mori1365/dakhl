using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class InvoiceEditorWindow : Window
{
    private readonly int _invoiceId;
    private readonly InvoiceType _initialType = InvoiceType.Sale;
    private readonly bool _editMode;
    private readonly bool _proforma;
    private Invoice? _existing;
    private InvoiceType _invoiceType = InvoiceType.Sale;

    public ObservableCollection<InvoiceLineDraft> Lines { get; } = new();
    public ObservableCollection<Product> ProductOptions { get; } = new();
    public ObservableCollection<AccountOption> AccountOptions { get; } = new();
    public ObservableCollection<TreasuryOption> CashOptions { get; } = new();
    public ObservableCollection<TreasuryOption> BankOptions { get; } = new();
    public ObservableCollection<CashPaymentDraft> CashPayments { get; } = new();
    public ObservableCollection<ChequePaymentDraft> ChequePayments { get; } = new();
    public ObservableCollection<InstallmentPaymentDraft> InstallmentPayments { get; } = new();

    public InvoiceEditorWindow(int invoiceId = 0, InvoiceType initialType = InvoiceType.Sale, bool editMode = false, bool proforma = false)
    {
        InitializeComponent();
        // Keep the dialog inside the visible work area on smaller / scaled screens.
        var workArea = SystemParameters.WorkArea;
        Width = Math.Min(Width, Math.Max(MinWidth, workArea.Width - 48));
        Height = Math.Min(Height, Math.Max(MinHeight, workArea.Height - 48));
        _invoiceId = invoiceId;
        _initialType = initialType;
        _editMode = editMode && invoiceId > 0;
        _proforma = proforma && invoiceId == 0;
        DataContext = this;
        LinesList.ItemsSource = Lines;
        CashPaymentsList.ItemsSource = CashPayments;
        ChequePaymentsList.ItemsSource = ChequePayments;
        InstallmentPaymentsList.ItemsSource = InstallmentPayments;
        var today = DateTime.Today;
        InvoiceDatePicker.SelectedDate = today;
        DueDatePicker.SelectedDate = today.AddDays(30);
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        await LoadTreasuryOptionsAsync();
        await LoadProductOptionsAsync();
        if (_invoiceId > 0)
        {
            _existing = await AppServices.Invoices.GetByIdAsync(_invoiceId);
            if (_existing is null)
            {
                UiMessage.Error("فاکتور مورد نظر یافت نشد.");
                Close();
                return;
            }

            await LoadExistingAsync(_existing);
            return;
        }

        await PrepareNewAsync();
    }

    private async Task LoadTreasuryOptionsAsync()
    {
        CashOptions.Clear();
        BankOptions.Clear();
        foreach (var cashbox in await AppServices.Treasury.GetCashboxesAsync())
            CashOptions.Add(TreasuryOption.ForCashbox(cashbox));
        foreach (var bank in await AppServices.Treasury.GetBanksAsync())
        {
            var option = TreasuryOption.ForBank(bank);
            CashOptions.Add(option);
            BankOptions.Add(option);
        }
        DownPaymentAccountCombo.ItemsSource = CashOptions;
    }

    private async Task LoadProductOptionsAsync()
    {
        ProductOptions.Clear();
        foreach (var product in await AppServices.Products.GetAllAsync(null, true))
            ProductOptions.Add(product);
    }

    private async Task PrepareNewAsync()
    {
        if (_proforma)
        {
            _invoiceType = InvoiceType.Sale;
            SelectComboByTag(TypeCombo, (int)InvoiceType.Sale);
            TypeCombo.IsEnabled = false;
            SelectComboByTag(PaymentCombo, (int)PaymentType.Credit);
            PaymentCombo.IsEnabled = false;
            HeaderTitle.Text = "صدور پیش‌فاکتور";
            HeaderSubtitle.Text = "پیش‌فاکتور سند حسابداری و خروج انبار ایجاد نمی‌کند و بعداً به فاکتور قطعی تبدیل می‌شود";
            NumberBox.Text = FaText.Digits(await AppServices.Invoices.GetNextNumberAsync(_invoiceType, proforma: true));
            await LoadPartiesAsync();
            await LoadAccountsAsync();
            AddLine();
            RecalcTotals();
            UpdatePanels();
            return;
        }

        _invoiceType = _initialType;
        SelectComboByTag(TypeCombo, (int)_invoiceType);
        HeaderTitle.Text = InvoiceTitle(_invoiceType);
        if (_invoiceType is InvoiceType.SaleReturn or InvoiceType.PurchaseReturn)
        {
            SelectComboByTag(PaymentCombo, (int)PaymentType.Credit);
            PaymentCombo.IsEnabled = false;
        }
        NumberBox.Text = FaText.Digits(await AppServices.Invoices.GetNextNumberAsync(_invoiceType));
        await LoadPartiesAsync();
        await LoadAccountsAsync();
        AddLine();
        RecalcTotals();
        UpdatePanels();
    }

    private static string InvoiceTitle(InvoiceType type) => type switch
    {
        InvoiceType.Sale => "صدور فاکتور فروش",
        InvoiceType.Purchase => "ثبت فاکتور خرید",
        InvoiceType.SaleReturn => "ثبت برگشت از فروش",
        InvoiceType.PurchaseReturn => "ثبت برگشت از خرید",
        _ => "فاکتور"
    };

    private async Task LoadExistingAsync(Invoice invoice)
    {
        _invoiceType = invoice.Type;
        SelectComboByTag(TypeCombo, (int)invoice.Type);
        SelectComboByTag(PaymentCombo, (int)invoice.PaymentType);
        NumberBox.Text = FaText.Digits(invoice.Number);
        InvoiceDatePicker.SelectedDate = invoice.InvoiceDate;
        DueDatePicker.SelectedDate = invoice.DueDate;
        DescriptionBox.Text = FaText.Digits(invoice.Description ?? "");
        ReferenceBox.Text = "";
        DownPaymentBox.Text = UiFormat.Money(invoice.DownPayment);
        DiscountTotalBox.Text = UiFormat.Money(invoice.DiscountTotal);
        if (_editMode)
        {
            SelectComboByTag(PaymentCombo, (int)PaymentType.Credit);
            PaymentCombo.IsEnabled = false;
        }

        CashPayments.Clear();
        foreach (var row in invoice.CashPayments)
        {
            CashPayments.Add(new CashPaymentDraft
            {
                Id = row.Id,
                TreasuryKey = row.CashboxId is int cid ? "cashbox:" + cid :
                              row.BankAccountId is int bid ? "bank:" + bid : "",
                AmountText = UiFormat.Money(row.Amount),
                Description = FaText.Digits(row.Description ?? "")
            });
        }

        ChequePayments.Clear();
        foreach (var row in invoice.ChequePayments)
        {
            ChequePayments.Add(new ChequePaymentDraft
            {
                Id = row.Id,
                Number = FaText.Digits(row.Number),
                Serial = FaText.Digits(row.Serial ?? ""),
                SayadId = FaText.Digits(row.SayadId ?? ""),
                BankName = FaText.Digits(row.BankName),
                AccountNumber = FaText.Digits(row.AccountNumber ?? ""),
                AmountText = UiFormat.Money(row.Amount),
                DueDate = row.DueDate ?? invoice.InvoiceDate,
                DepositKey = row.DepositBankAccountId is int dbid ? "bank:" + dbid : ""
            });
        }

        InstallmentPayments.Clear();
        foreach (var row in invoice.InstallmentPayments)
        {
            InstallmentPayments.Add(new InstallmentPaymentDraft
            {
                Id = row.Id,
                AmountText = UiFormat.Money(row.Amount),
                DueDate = row.DueDate ?? invoice.InvoiceDate
            });
        }

        await LoadPartiesAsync();
        await LoadAccountsAsync();
        if (invoice.PartyId > 0) PartyCombo.SelectedValue = invoice.PartyId;
        foreach (var line in invoice.Lines)
        {
            Lines.Add(new InvoiceLineDraft
            {
                ProductId = line.ProductId,
                AccountId = line.AccountId,
                Description = FaText.Digits(line.Description),
                QuantityText = UiFormat.Number(line.Quantity, "0.##"),
                UnitPriceText = UiFormat.Money(line.UnitPrice),
                DiscountText = UiFormat.Money(line.Discount),
                TaxRateText = UiFormat.Number(line.TaxRate, "0.##")
            });
        }
        if (Lines.Count == 0) AddLine();

        HeaderTitle.Text = FaText.Digits($"{(invoice.Status == InvoiceStatus.Proforma ? "پیش‌فاکتور" : "فاکتور")} {invoice.TypeName} — {invoice.Number}");
        HeaderSubtitle.Text = FaText.Digits($"{invoice.PartyNameOrWalkIn} · {UiFormat.DateLong(invoice.InvoiceDate)} · {invoice.PaymentTypeName}");
        ModeBadge.Visibility = Visibility.Visible;
        PrintButton.Visibility = Visibility.Visible;
        AttachmentButton.Visibility = Visibility.Visible;

        if (_editMode)
        {
            EditorPanel.IsEnabled = true;
            ViewModeNotice.Visibility = Visibility.Collapsed;
            SaveButton.Visibility = Visibility.Visible;
            SaveButtonText.Text = "ذخیره تغییرات";
            ModeBadge.Background = (System.Windows.Media.Brush)FindResource("PrimarySoftBrush");
            ModeBadge.Child = new TextBlock
            {
                Text = "حالت ویرایش",
                FontSize = 9.5,
                Foreground = (System.Windows.Media.Brush)FindResource("PrimaryDarkBrush")
            };
            UpdatePanels();
        }
        else
        {
            ViewModeNotice.Visibility = Visibility.Visible;
            EditorPanel.IsEnabled = false;
            SaveButton.Visibility = Visibility.Collapsed;
            CloseButton.Visibility = Visibility.Visible;
            if (invoice.Status != InvoiceStatus.Cancelled && invoice.PaidAmount <= 0.009m)
                CancelInvoiceButton.Visibility = Visibility.Visible;
            if (invoice.Status == InvoiceStatus.Proforma)
            {
                ConvertProformaButton.Visibility = Visibility.Visible;
                ModeBadge.Background = (System.Windows.Media.Brush)FindResource("InfoSoftBrush");
                ModeBadge.Child = new TextBlock { Text = "پیش‌فاکتور", FontSize = 9.5, Foreground = (System.Windows.Media.Brush)FindResource("InfoBrush") };
            }
            else if (invoice.Status == InvoiceStatus.Converted)
            {
                ModeBadge.Background = (System.Windows.Media.Brush)FindResource("SuccessSoftBrush");
                ModeBadge.Child = new TextBlock { Text = "تبدیل به فاکتور", FontSize = 9.5, Foreground = (System.Windows.Media.Brush)FindResource("SuccessBrush") };
            }
            else if (invoice.Status == InvoiceStatus.Cancelled)
            {
                ModeBadge.Background = (System.Windows.Media.Brush)FindResource("DangerSoftBrush");
                ModeBadge.Child = new TextBlock { Text = "لغو شده", FontSize = 9.5, Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush") };
            }
            else
            {
                ModeBadge.Background = (System.Windows.Media.Brush)FindResource("WarningSoftBrush");
                ModeBadge.Child = new TextBlock { Text = "قابل مشاهده — ثبت شده", FontSize = 9.5, Foreground = (System.Windows.Media.Brush)FindResource("WarningBrush") };
            }
        }
        RecalcTotals();
    }

    private async Task LoadPartiesAsync()
    {
        var parties = await AppServices.Parties.GetAllAsync();
        var options = parties.Where(p => p.Type is not (PartyType.Employee or PartyType.Shareholder))
            .Select(p => new PartyOption { Id = p.Id, Name = p.Name, Display = FaText.Digits($"{p.Name} — {p.TypeName}") }).ToList();
        PartyCombo.ItemsSource = options;
        if (options.Count == 0) PartyCombo.SelectedIndex = -1;
    }

    private async Task LoadAccountsAsync()
    {
        var all = await AppServices.Accounts.GetAllAsync();
        AccountOptions.Clear();
        var type = _invoiceType is InvoiceType.Sale or InvoiceType.SaleReturn ? AccountType.Revenue : AccountType.Expense;
        foreach (var account in all.Where(a => a.IsPostable && a.IsActive && a.Type == type).OrderBy(a => a.Code))
            AccountOptions.Add(new AccountOption
            {
                Id = account.Id,
                Code = account.Code,
                Name = account.Name,
                Display = FaText.Digits($"{account.Code} — {account.Name}")
            });

        var defaultCode = type == AccountType.Revenue ? "4101" : "5101";
        var defaultAccount = AccountOptions.FirstOrDefault(a => a.Code == defaultCode) ?? AccountOptions.FirstOrDefault();
        foreach (var line in Lines.Where(l => l.AccountId == 0))
            line.AccountId = defaultAccount?.Id ?? 0;
    }

    private void UpdatePanels()
    {
        var payment = PaymentCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var p)
            ? (PaymentType)p : PaymentType.Cash;
        var credit = payment == PaymentType.Credit;
        InstallmentDownPaymentPanel.Visibility = payment == PaymentType.Installment ? Visibility.Visible : Visibility.Collapsed;
        CashPanel.Visibility = !credit && payment is PaymentType.Cash or PaymentType.Combined ? Visibility.Visible : Visibility.Collapsed;
        ChequePanel.Visibility = !credit && payment is PaymentType.Cheque or PaymentType.Combined ? Visibility.Visible : Visibility.Collapsed;
        InstallmentPanel.Visibility = !credit && payment is PaymentType.Installment or PaymentType.Combined ? Visibility.Visible : Visibility.Collapsed;

        DownPaymentField.Visibility = payment == PaymentType.Installment ? Visibility.Visible : Visibility.Collapsed;
        DownPaymentAccountField.Visibility = payment == PaymentType.Installment ? Visibility.Visible : Visibility.Collapsed;
        PaymentHintText.Text = _proforma
            ? "پیش‌فاکتور سند حسابداری، پرداخت یا خروج انبار ایجاد نمی‌کند؛ بعداً می‌توانید آن را به فاکتور قطعی تبدیل کنید"
            : payment switch
        {
            PaymentType.Cash => "مبلغ فاکتور می‌تواند از چند کارت یا چند صندوق/حساب به‌صورت ردیف‌های مستقل پرداخت شود",
            PaymentType.Cheque => "برای هر چک یک ردیف مستقل با شماره، بانک، مبلغ و سررسید ثبت کنید",
            PaymentType.Installment => "طرح اقساط و سررسیدها به‌صورت خودکار 생성 می‌شوند",
            PaymentType.Combined => "جمع مبالغ نقد، چک و اقساط باید برابر مبلغ کل فاکتور باشد",
            PaymentType.Credit => "کل مبلغ به‌صورت نسیه ثبت می‌شود و بعداً از خزانه تسویه می‌شود",
            _ => ""
        };
        if (_invoiceId == 0 && !credit && !_proforma) EnsurePaymentRows(payment);
        RecalcTotals();
    }

    private async void TypeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        if (_proforma && _invoiceId == 0) { _invoiceType = InvoiceType.Sale; return; }
        _invoiceType = TypeCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var t)
            ? (InvoiceType)t : InvoiceType.Sale;
        await LoadAccountsAsync();
        HeaderTitle.Text = InvoiceTitle(_invoiceType);
        if (_invoiceType is InvoiceType.SaleReturn or InvoiceType.PurchaseReturn)
        {
            SelectComboByTag(PaymentCombo, (int)PaymentType.Credit);
            PaymentCombo.IsEnabled = false;
        }
        else if (_editMode)
        {
            PaymentCombo.IsEnabled = false;
        }
        else
        {
            PaymentCombo.IsEnabled = true;
        }
        if (_invoiceId == 0)
        {
            NumberBox.Text = FaText.Digits(await AppServices.Invoices.GetNextNumberAsync(_invoiceType));
            var sale = _invoiceType is InvoiceType.Sale or InvoiceType.SaleReturn;
            foreach (var line in Lines.Where(l => l.ProductId is int))
            {
                var product = ProductOptions.FirstOrDefault(p => p.Id == line.ProductId);
                if (product is null) continue;
                var accountId = sale ? product.SalesAccountId : product.PurchaseAccountId;
                if (accountId is not int id || AccountOptions.All(a => a.Id != id))
                {
                    var defaultCode = sale ? "4101" : "5101";
                    accountId = (AccountOptions.FirstOrDefault(a => a.Code == defaultCode) ?? AccountOptions.FirstOrDefault())?.Id;
                }
                if (accountId is int account) line.AccountId = account;
                line.UnitPriceText = UiFormat.Money(sale ? product.SalePrice : product.PurchasePrice);
            }
        }
        RecalcTotals();
    }

    private void PaymentCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        UpdatePanels();
    }

    private void PartyCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) { }

    private void ProductCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || (_invoiceId > 0 && !_editMode)) return;
        if (sender is not ComboBox { SelectedItem: Product product } combo) return;
        if (combo.DataContext is not InvoiceLineDraft line) return;

        var sale = _invoiceType is InvoiceType.Sale or InvoiceType.SaleReturn;
        var accountId = sale ? product.SalesAccountId : product.PurchaseAccountId;
        if (accountId is not int id || AccountOptions.All(a => a.Id != id))
        {
            var defaultCode = sale ? "4101" : "5101";
            accountId = (AccountOptions.FirstOrDefault(a => a.Code == defaultCode) ?? AccountOptions.FirstOrDefault())?.Id;
        }

        line.ProductId = product.Id;
        line.Description = product.Name;
        line.UnitPriceText = UiFormat.Money(sale ? product.SalePrice : product.PurchasePrice);
        line.TaxRateText = "۰";
        if (accountId is int account) line.AccountId = account;
        RecalcTotals();
    }

    private void AddLine()
    {
        var type = _invoiceType is InvoiceType.Sale or InvoiceType.SaleReturn ? AccountType.Revenue : AccountType.Expense;
        var defaultCode = type == AccountType.Revenue ? "4101" : "5101";
        var account = AccountOptions.FirstOrDefault(a => a.Code == defaultCode) ?? AccountOptions.FirstOrDefault();
        Lines.Add(new InvoiceLineDraft { AccountId = account?.Id ?? 0, TaxRateText = "۰", QuantityText = "۱", UnitPriceText = "۰", DiscountText = "۰" });
        RecalcTotals();
    }

    private void AddLine_Click(object sender, RoutedEventArgs e) => AddLine();

    private void BarcodeBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        if (_invoiceId > 0 && !_editMode) return;

        var code = FaText.NormalizeDigits(BarcodeBox.Text).Trim();
        if (code.Length == 0) return;

        var product = ProductOptions.FirstOrDefault(p => string.Equals(p.Barcode, code, StringComparison.OrdinalIgnoreCase))
                      ?? ProductOptions.FirstOrDefault(p => string.Equals(p.Code, code, StringComparison.OrdinalIgnoreCase));
        if (product is null || !product.IsActive)
        {
            UiMessage.Error($"کالایی با بارکد یا کد «{code}» یافت نشد.");
            BarcodeBox.SelectAll();
            return;
        }

        var sale = _invoiceType is InvoiceType.Sale or InvoiceType.SaleReturn;
        var accountId = sale ? product.SalesAccountId : product.PurchaseAccountId;
        if (accountId is not int id || AccountOptions.All(a => a.Id != id))
        {
            var defaultCode = sale ? "4101" : "5101";
            accountId = (AccountOptions.FirstOrDefault(a => a.Code == defaultCode) ?? AccountOptions.FirstOrDefault())?.Id;
        }

        Lines.Add(new InvoiceLineDraft
        {
            ProductId = product.Id,
            Description = product.Name,
            UnitPriceText = UiFormat.Money(sale ? product.SalePrice : product.PurchasePrice),
            TaxRateText = "۰",
            QuantityText = "۱",
            DiscountText = "۰",
            AccountId = accountId ?? 0
        });
        BarcodeBox.Clear();
        RecalcTotals();
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: InvoiceLineDraft draft }) Lines.Remove(draft);
        RecalcTotals();
    }

    private void LineAmount_Changed(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || (_invoiceId > 0 && !_editMode)) return;
        Dispatcher.BeginInvoke(new Action(RecalcTotals));
    }

    private void DiscountTotal_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || (_invoiceId > 0 && !_editMode)) return;
        Dispatcher.BeginInvoke(new Action(RecalcTotals));
    }

    private void DownPaymentBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || (_invoiceId > 0 && !_editMode)) return;
        Dispatcher.BeginInvoke(new Action(RecalcTotals));
    }

    private void PaymentAmount_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded || (_invoiceId > 0 && !_editMode)) return;
        Dispatcher.BeginInvoke(new Action(RecalcTotals));
    }

    private void RecalcTotals()
    {
        var subtotal = Lines.Sum(l => l.NetAmount);
        var lineDiscount = Lines.Sum(l => l.Discount);
        var invoiceDiscount = Math.Clamp(UiFormat.ParseAmount(DiscountTotalBox.Text), 0m, Math.Max(0m, subtotal));
        var discount = lineDiscount + invoiceDiscount;
        var tax = Lines.Sum(l => l.TaxAmount);
        var total = Math.Max(0m, subtotal - invoiceDiscount + tax);
        SubtotalText.Text = UiFormat.MoneyWithUnit(subtotal);
        DiscountText.Text = UiFormat.MoneyWithUnit(discount);
        TaxText.Text = UiFormat.MoneyWithUnit(tax);
        TotalText.Text = UiFormat.MoneyWithUnit(total);
        LinesEmptyText.Visibility = Lines.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        var payment = PaymentCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var p)
            ? (PaymentType)p : PaymentType.Cash;
        var credit = payment == PaymentType.Credit;
        var cash = CashPayments.Sum(x => UiFormat.ParseAmount(x.AmountText));
        var cheque = ChequePayments.Sum(x => UiFormat.ParseAmount(x.AmountText));
        var installments = InstallmentPayments.Sum(x => UiFormat.ParseAmount(x.AmountText));
        var down = payment == PaymentType.Installment
            ? Math.Min(UiFormat.ParseAmount(DownPaymentBox.Text), total) : 0m;
        var allocated = cash + cheque + installments + down;

        // Keep single-row payment modes in sync with total (discount/tax/line edits).
        // Do not auto-adjust combined mode because allocation across methods is ambiguous.
        if (!credit && total >= 0 && payment != PaymentType.Combined)
        {
            var share = payment == PaymentType.Installment ? Math.Max(0, total - down) : total;
            if (payment == PaymentType.Cash && CashPayments.Count == 1)
            {
                var current = UiFormat.ParseAmount(CashPayments[0].AmountText);
                if (Math.Abs(current - share) > 0.009m)
                    CashPayments[0].AmountText = UiFormat.Money(share);
            }
            else if (payment == PaymentType.Cheque && ChequePayments.Count == 1)
            {
                var current = UiFormat.ParseAmount(ChequePayments[0].AmountText);
                if (Math.Abs(current - share) > 0.009m)
                    ChequePayments[0].AmountText = UiFormat.Money(share);
            }
            else if (payment == PaymentType.Installment && InstallmentPayments.Count == 1)
            {
                var current = UiFormat.ParseAmount(InstallmentPayments[0].AmountText);
                if (Math.Abs(current - share) > 0.009m)
                    InstallmentPayments[0].AmountText = UiFormat.Money(share);
            }

            cash = CashPayments.Sum(x => UiFormat.ParseAmount(x.AmountText));
            cheque = ChequePayments.Sum(x => UiFormat.ParseAmount(x.AmountText));
            installments = InstallmentPayments.Sum(x => UiFormat.ParseAmount(x.AmountText));
            allocated = cash + cheque + installments + down;
        }

        PaymentAllocatedText.Text = UiFormat.Money(allocated);
        var remaining = total - allocated;
        PaymentRemainingText.Text = UiFormat.Money(Math.Abs(remaining) <= 0.01m ? 0m : remaining);
        PaymentRemainingText.Foreground = Math.Abs(remaining) <= 0.01m
            ? (System.Windows.Media.Brush)FindResource("PrimaryDarkBrush")
            : (System.Windows.Media.Brush)FindResource("DangerBrush");

        CashEmptyText.Visibility = CashPayments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChequeEmptyText.Visibility = ChequePayments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        InstallmentEmptyText.Visibility = InstallmentPayments.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

        if (payment == PaymentType.Installment)
        {
            var downRemaining = Math.Max(0, total - down - installments);
            InstallmentRemainingText.Text = "مانده اقساط: " + UiFormat.MoneyWithUnit(downRemaining);
            InstallmentRemainingText.Visibility = Visibility.Visible;
            RemainingLabel.Visibility = Visibility.Collapsed;
            PaymentRemainingText.Visibility = Visibility.Collapsed;
        }
        else
        {
            InstallmentRemainingText.Text = "";
            InstallmentRemainingText.Visibility = Visibility.Collapsed;
            RemainingLabel.Visibility = Visibility.Visible;
            PaymentRemainingText.Visibility = Visibility.Visible;
        }
    }

    private void EnsurePaymentRows(PaymentType payment)
    {
        var total = Lines.Sum(l => l.LineTotal);
        if (payment == PaymentType.Cash && CashPayments.Count == 0)
            AddCashPayment(total);
        else if (payment == PaymentType.Cheque && ChequePayments.Count == 0)
            AddChequePayment(total);
        else if (payment == PaymentType.Installment && InstallmentPayments.Count == 0)
            AddInstallmentPayment(Math.Max(0, total - UiFormat.ParseAmount(DownPaymentBox.Text)));
        else if (payment == PaymentType.Combined)
        {
            if (CashPayments.Count == 0) AddCashPayment(0);
            if (ChequePayments.Count == 0) AddChequePayment(0);
            if (InstallmentPayments.Count == 0) AddInstallmentPayment(total);
        }
    }

    private void AddCashPayment(decimal amount)
    {
        CashPayments.Add(new CashPaymentDraft
        {
            TreasuryKey = CashOptions.FirstOrDefault()?.Key ?? "",
            AmountText = UiFormat.Money(amount)
        });
    }

    private void AddChequePayment(decimal amount)
    {
        ChequePayments.Add(new ChequePaymentDraft
        {
            AmountText = UiFormat.Money(amount),
            DueDate = DueDatePicker.SelectedDate ?? DateTime.Today.AddDays(30),
            DepositKey = BankOptions.FirstOrDefault()?.Key ?? ""
        });
    }

    private void AddInstallmentPayment(decimal amount)
    {
        var next = InstallmentPayments.LastOrDefault()?.DueDate ?? DateTime.Today;
        InstallmentPayments.Add(new InstallmentPaymentDraft
        {
            AmountText = UiFormat.Money(amount),
            DueDate = PersianDateUtil.AddMonths(next, 1)
        });
    }

    private void AddCashPayment_Click(object sender, RoutedEventArgs e)
    {
        AddCashPayment(Math.Max(0, Lines.Sum(l => l.LineTotal) -
            CashPayments.Sum(x => UiFormat.ParseAmount(x.AmountText)) -
            ChequePayments.Sum(x => UiFormat.ParseAmount(x.AmountText)) -
            InstallmentPayments.Sum(x => UiFormat.ParseAmount(x.AmountText)) -
            (PaymentCombo.SelectedItem is ComboBoxItem { Tag: "3" } ? UiFormat.ParseAmount(DownPaymentBox.Text) : 0m)));
        RecalcTotals();
    }

    private void AddChequePayment_Click(object sender, RoutedEventArgs e)
    {
        AddChequePayment(0);
        RecalcTotals();
    }

    private void AddInstallmentPayment_Click(object sender, RoutedEventArgs e)
    {
        AddInstallmentPayment(0);
        RecalcTotals();
    }

    private void RemoveCashPayment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: CashPaymentDraft draft }) CashPayments.Remove(draft);
        RecalcTotals();
    }

    private void RemoveChequePayment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: ChequePaymentDraft draft }) ChequePayments.Remove(draft);
        RecalcTotals();
    }

    private void RemoveInstallmentPayment_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: InstallmentPaymentDraft draft }) InstallmentPayments.Remove(draft);
        RecalcTotals();
    }

    private static bool TryParseTreasuryKey(string? key, out string kind, out int id)
    {
        kind = "";
        id = 0;
        if (string.IsNullOrWhiteSpace(key)) return false;
        var parts = key.Split(':', 2);
        if (parts.Length != 2 || !int.TryParse(parts[1], out id)) return false;
        kind = parts[0];
        return kind is "cashbox" or "bank";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PartyCombo.SelectedValue is not int partyId || partyId <= 0)
        {
            UiMessage.Error("طرف حساب را انتخاب کنید.");
            return;
        }
        if (Lines.Count == 0)
        {
            UiMessage.Error("حداقل یک ردیف برای فاکتور وارد کنید.");
            return;
        }
        foreach (var line in Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Description))
            {
                UiMessage.Error("شرح همه ردیف‌ها را وارد کنید.");
                return;
            }
            if (line.AccountId <= 0)
            {
                UiMessage.Error("حساب مرتبط همه ردیف‌ها را انتخاب کنید.");
                return;
            }
        }
        if (Lines.Sum(l => l.LineTotal) <= 0)
        {
            UiMessage.Error("مبلغ فاکتور باید بزرگ‌تر از صفر باشد.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var invoice = new Invoice
            {
                Id = _invoiceId,
                Number = FaText.NormalizeDigits(NumberBox.Text),
                Type = _invoiceType,
                InvoiceDate = InvoiceDatePicker.SelectedDate ?? DateTime.Today,
                DueDate = DueDatePicker.SelectedDate,
                PartyId = partyId,
                Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : FaText.NormalizeDigits(DescriptionBox.Text).Trim(),
                PaymentType = PaymentCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var p)
                    ? (PaymentType)p : PaymentType.Cash,
                Status = _proforma ? InvoiceStatus.Proforma : InvoiceStatus.Posted
            };

            foreach (var draft in Lines)
            {
                invoice.Lines.Add(new InvoiceLine
                {
                    ProductId = draft.ProductId,
                    Description = FaText.NormalizeDigits(draft.Description).Trim(),
                    AccountId = draft.AccountId,
                    Quantity = draft.Quantity,
                    UnitPrice = draft.UnitPrice,
                    Discount = draft.Discount,
                    TaxRate = draft.TaxRate
                });
            }

            invoice.Subtotal = Math.Round(invoice.Lines.Sum(x => x.NetAmount), 2);
            invoice.DiscountTotal = Math.Clamp(UiFormat.ParseAmount(DiscountTotalBox.Text), 0m, invoice.Subtotal);

            var payment = invoice.PaymentType;

            foreach (var row in CashPayments)
            {
                var amount = UiFormat.ParseAmount(row.AmountText);
                if (amount <= 0) continue;
                var cash = new InvoiceCashPayment
                {
                    Amount = amount,
                    Description = string.IsNullOrWhiteSpace(row.Description) ? null : FaText.NormalizeDigits(row.Description).Trim()
                };
                if (TryParseTreasuryKey(row.TreasuryKey, out var kind, out var id))
                {
                    if (kind == "cashbox") cash.CashboxId = id; else cash.BankAccountId = id;
                }
                invoice.CashPayments.Add(cash);
            }

            foreach (var row in ChequePayments)
            {
                var amount = UiFormat.ParseAmount(row.AmountText);
                if (amount <= 0) continue;
                var cheque = new InvoiceChequePayment
                {
                    Number = FaText.NormalizeDigits(row.Number).Trim(),
                    Serial = string.IsNullOrWhiteSpace(row.Serial) ? null : FaText.NormalizeDigits(row.Serial).Trim(),
                    SayadId = string.IsNullOrWhiteSpace(row.SayadId) ? null : FaText.NormalizeDigits(row.SayadId).Trim(),
                    BankName = FaText.NormalizeDigits(row.BankName).Trim(),
                    AccountNumber = string.IsNullOrWhiteSpace(row.AccountNumber) ? null : FaText.NormalizeDigits(row.AccountNumber).Trim(),
                    Amount = amount,
                    DueDate = row.DueDate
                };
                if (TryParseTreasuryKey(row.DepositKey, out var kind, out var id))
                    cheque.DepositBankAccountId = id;
                invoice.ChequePayments.Add(cheque);
            }

            foreach (var row in InstallmentPayments)
            {
                var amount = UiFormat.ParseAmount(row.AmountText);
                if (amount <= 0) continue;
                invoice.InstallmentPayments.Add(new InvoiceInstallmentPayment
                {
                    Amount = amount,
                    DueDate = row.DueDate
                });
            }

            if (payment == PaymentType.Installment)
            {
                invoice.DownPayment = Math.Max(0, UiFormat.ParseAmount(DownPaymentBox.Text));
                if (invoice.DownPayment > 0)
                {
                    if (!TryParseTreasuryKey(DownPaymentAccountCombo.SelectedValue as string, out var kind, out var id))
                    {
                        UiMessage.Error("برای پیش‌پرداخت، حساب دریافت/پرداخت را انتخاب کنید.");
                        return;
                    }
                    if (kind == "cashbox") invoice.DownPaymentCashboxId = id;
                    else invoice.DownPaymentBankAccountId = id;
                }
            }
            else
            {
                invoice.DownPayment = 0;
            }

            var result = _editMode
                ? await AppServices.Invoices.UpdateAsync(invoice)
                : await AppServices.Invoices.CreateAsync(invoice);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? (_editMode ? "ویرایش فاکتور انجام نشد." : "ثبت فاکتور انجام نشد."));
                return;
            }

            UiMessage.Info(_editMode
                ? $"فاکتور شماره {invoice.Number} با موفقیت ویرایش شد."
                : $"فاکتور شماره {invoice.Number} با موفقیت ثبت شد.", _editMode ? "ویرایش فاکتور" : "ثبت فاکتور");
            await AppServices.Audit.LogAsync(_editMode ? "ویرایش" : "ایجاد", "invoice",
                invoice.Id == 0 ? null : invoice.Id, $"فاکتور {invoice.Number} ذخیره شد.");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت فاکتور با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private async void CancelInvoice_Click(object sender, RoutedEventArgs e)
    {
        if (_existing is null) return;
        if (_existing.Status == InvoiceStatus.Proforma)
        {
            if (!UiMessage.Confirm($"پیش‌فاکتور {_existing.Number} لغو شود؟")) return;
            var cancel = await AppServices.Invoices.CancelAsync(_existing.Id);
            if (!cancel.Success) { UiMessage.Error(cancel.Error ?? "لغو پیش‌فاکتور انجام نشد."); return; }
            UiMessage.Info("پیش‌فاکتور لغو شد.");
            DialogResult = true;
            return;
        }
        if (!UiMessage.Confirm($"فاکتور {_existing.Number} لغو شود؟ سند برگشتی به‌صورت خودکار ثبت می‌شود.")) return;
        var result = await AppServices.Invoices.CancelAsync(_existing.Id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "لغو فاکتور انجام نشد.");
            return;
        }
        UiMessage.Info("فاکتور با موفقیت لغو شد.");
        DialogResult = true;
    }

    private async void ConvertProforma_Click(object sender, RoutedEventArgs e)
    {
        if (_existing is null || _existing.Status != InvoiceStatus.Proforma) return;
        if (!UiMessage.Confirm($"پیش‌فاکتور {_existing.Number} به فاکتور فروش قطعی (نسیه) تبدیل شود؟\nسند حسابداری، موجودی و مطالبات به‌صورت خودکار ثبت می‌شوند.")) return;
        var result = await AppServices.Invoices.ConvertProformaAsync(_existing.Id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "تبدیل پیش‌فاکتور ناموفق بود.");
            return;
        }
        var created = await AppServices.Invoices.GetByIdAsync(result.Value);
        UiMessage.Info($"پیش‌فاکتور به فاکتور شماره {created?.Number ?? result.Value.ToString()} تبدیل شد.");
        await AppServices.Audit.LogAsync("تبدیل", "invoice", result.Value,
            $"تبدیل پیش‌فاکتور {_existing.Number} به فاکتور {created?.Number}");
        DialogResult = true;
    }

    private void Attachments_Click(object sender, RoutedEventArgs e)
    {
        if (_existing is null) return;
        new AttachmentsWindow("invoice", _existing.Id,
            FaText.Digits($"فاکتور {_existing.TypeName} — {_existing.Number}")) { Owner = this }.ShowDialog();
    }

    private async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_existing is null) return;
        var settings = await AppServices.Maintenance.GetSettingsAsync();
        var compact = string.Equals(settings.GetValueOrDefault("print_template"), "compact", StringComparison.OrdinalIgnoreCase);
        var doc = ReportDocumentBuilder.InvoiceDocument(_existing,
            companyName: settings.GetValueOrDefault("company_name"),
            phone: settings.GetValueOrDefault("company_phone"),
            economicCode: settings.GetValueOrDefault("company_economic_code"),
            address: settings.GetValueOrDefault("company_address"),
            footerNote: settings.GetValueOrDefault("invoice_footer"),
            logo: BrandingStore.Load(settings.GetValueOrDefault("company_logo")),
            compact: compact);
        new PrintPreviewWindow(doc, FaText.Digits("فاکتور " + _existing.Number)) { Owner = this }.ShowDialog();
    }

    private static void SelectComboByTag(ComboBox combo, int value)
    {
        foreach (var item in combo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && int.TryParse(tag, out var parsed) && parsed == value)
            {
                item.IsSelected = true;
                return;
            }
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}

public sealed class PartyOption
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public string Display { get; set; } = "";
    public override string ToString() => Display;
}

public sealed class AccountOption
{
    public int Id { get; set; }
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public string Display { get; set; } = "";
    public override string ToString() => Display;
}

public sealed class TreasuryOption
{
    public string Key { get; set; } = "";
    public string Kind { get; set; } = "";
    public int Id { get; set; }
    public string Display { get; set; } = "";
    public ImageSource? Logo { get; set; }
    public string IconText => Kind == "cashbox" ? "ن" : "ب";
    public override string ToString() => Display;

    public static TreasuryOption ForCashbox(Cashbox cashbox) => new()
    {
        Key = "cashbox:" + cashbox.Id,
        Kind = "cashbox",
        Id = cashbox.Id,
        Display = FaText.Digits($"صندوق — {cashbox.Name}")
    };

    public static TreasuryOption ForBank(BankAccount bank)
    {
        var code = string.IsNullOrWhiteSpace(bank.BankCode)
            ? BankCatalog.ResolveCode(bank.BankName)
            : bank.BankCode;
        return new TreasuryOption
        {
            Key = "bank:" + bank.Id,
            Kind = "bank",
            Id = bank.Id,
            Display = FaText.Digits($"بانک — {bank.Name} ({bank.BankName})"),
            Logo = BankLogoProvider.Get(code)
        };
    }
}

public sealed class CashPaymentDraft : INotifyPropertyChanged
{
    private string _treasuryKey = "";
    private string _amountText = "۰";
    private string _description = "";

    public int? Id { get; set; }
    public string TreasuryKey { get => _treasuryKey; set { _treasuryKey = value; OnPropertyChanged(); } }
    public string AmountText { get => _amountText; set { _amountText = value; OnPropertyChanged(); } }
    public string Description { get => _description; set { _description = value; OnPropertyChanged(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class ChequePaymentDraft : INotifyPropertyChanged
{
    private string _number = "";
    private string _serial = "";
    private string _sayadId = "";
    private string _bankName = "";
    private string _accountNumber = "";
    private string _amountText = "۰";
    private DateTime? _dueDate;
    private string _depositKey = "";

    public int? Id { get; set; }
    public string Number { get => _number; set { _number = value; OnPropertyChanged(); } }
    public string Serial { get => _serial; set { _serial = value; OnPropertyChanged(); } }
    public string SayadId { get => _sayadId; set { _sayadId = value; OnPropertyChanged(); } }
    public string BankName { get => _bankName; set { _bankName = value; OnPropertyChanged(); } }
    public string AccountNumber { get => _accountNumber; set { _accountNumber = value; OnPropertyChanged(); } }
    public string AmountText { get => _amountText; set { _amountText = value; OnPropertyChanged(); } }
    public DateTime? DueDate { get => _dueDate; set { _dueDate = value; OnPropertyChanged(); } }
    public string DepositKey { get => _depositKey; set { _depositKey = value; OnPropertyChanged(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class InstallmentPaymentDraft : INotifyPropertyChanged
{
    private string _amountText = "۰";
    private DateTime? _dueDate;

    public int? Id { get; set; }
    public string AmountText { get => _amountText; set { _amountText = value; OnPropertyChanged(); } }
    public DateTime? DueDate { get => _dueDate; set { _dueDate = value; OnPropertyChanged(); } }

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class InvoiceLineDraft : INotifyPropertyChanged
{
    private string _description = "";
    private int _accountId;
    private string _quantityText = "۱";
    private string _unitPriceText = "۰";
    private string _discountText = "۰";
    private string _taxRateText = "۰";

    public int? ProductId { get; set; }
    public string Description { get => _description; set { _description = value; OnPropertyChanged(); } }
    public int AccountId { get => _accountId; set { _accountId = value; OnPropertyChanged(); } }
    public string QuantityText { get => _quantityText; set { _quantityText = value; OnPropertyChanged(); OnPropertyChanged(nameof(LineTotal)); } }
    public string UnitPriceText { get => _unitPriceText; set { _unitPriceText = value; OnPropertyChanged(); OnPropertyChanged(nameof(LineTotal)); } }
    public string DiscountText { get => _discountText; set { _discountText = value; OnPropertyChanged(); OnPropertyChanged(nameof(LineTotal)); } }
    public string TaxRateText { get => _taxRateText; set { _taxRateText = value; OnPropertyChanged(); OnPropertyChanged(nameof(LineTotal)); } }

    public decimal Quantity => UiFormat.ParseAmount(QuantityText);
    public decimal UnitPrice => UiFormat.ParseAmount(UnitPriceText);
    public decimal Discount => UiFormat.ParseAmount(DiscountText);
    public decimal TaxRate => UiFormat.ParseAmount(TaxRateText);
    public decimal NetAmount => Math.Round((Quantity * UnitPrice) - Discount, 2);
    public decimal TaxAmount => Math.Round(NetAmount * TaxRate / 100m, 2);
    public decimal LineTotal => NetAmount + TaxAmount;

    public event PropertyChangedEventHandler? PropertyChanged;
    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
