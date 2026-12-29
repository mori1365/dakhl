using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class ReportsView : UserControl, IRefreshablePage
{
    private List<TrialBalanceRow> _trial = new();
    private ProfitLossReport? _profitLoss;
    private BalanceSheetReport? _balanceSheet;
    private List<ReportAmountRow> _revenueRows = new();
    private List<ReportAmountRow> _expenseRows = new();
    private List<ReportAmountRow> _balanceRows = new();
    private VatReport? _vatReport;
    private AgingReport? _agingReport;
    private SalesReport? _salesReport;
    private CashFlowReport? _cashFlowReport;
    private List<JournalEntry> _closings = new();
    private List<AuditEntry> _audit = new();
    private List<TreasuryAccountRow> _treasuryRows = new();
    private GrossProfitReport? _grossProfit;
    private InvoiceProfitReport? _invoiceProfit;

    public ReportsView()
    {
        InitializeComponent();
        TrialDatePicker.SelectedDate = DateTime.Today;
        BsDatePicker.SelectedDate = DateTime.Today;
        var yearStart = new DateTime(PersianDateUtil.Year(DateTime.Today), 1, 1);
        PlFromPicker.SelectedDate = yearStart;
        PlToPicker.SelectedDate = DateTime.Today;
        VatFromPicker.SelectedDate = yearStart;
        VatToPicker.SelectedDate = DateTime.Today;
        AgingDatePicker.SelectedDate = DateTime.Today;
        SalesFromPicker.SelectedDate = yearStart;
        SalesToPicker.SelectedDate = DateTime.Today;
        GpFromDatePicker.SelectedDate = yearStart;
        GpToDatePicker.SelectedDate = DateTime.Today;
        InvProfitFromPicker.SelectedDate = yearStart;
        InvProfitToPicker.SelectedDate = DateTime.Today;
        CashFromPicker.SelectedDate = yearStart;
        CashToPicker.SelectedDate = DateTime.Today;
        CloseYearDatePicker.SelectedDate = DateTime.Today;
        JournalFromPicker.SelectedDate = PersianDateUtil.StartOfMonth(DateTime.Today);
        JournalToPicker.SelectedDate = DateTime.Today;
        MonthlyFromPicker.SelectedDate = yearStart;
        MonthlyToPicker.SelectedDate = DateTime.Today;
        AuditFromPicker.SelectedDate = DateTime.Today.AddDays(-30);
        AuditToPicker.SelectedDate = DateTime.Today;
    }

    public async Task RefreshAsync()
    {
        await Task.WhenAll(LoadTrialAsync(), LoadProfitLossAsync(), LoadBalanceSheetAsync(), LoadVatAsync(),
            LoadAgingAsync(), LoadSalesAsync(), LoadCashFlowAsync(), LoadTreasuryAccountsAsync(),
            LoadClosingsAsync(), LoadJournalAsync(), LoadMonthlyProfitAsync(), LoadAuditAsync());
    }

    private async void RangePreset_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string preset } || ReportTabs.SelectedItem is not TabItem { Name: var tab })
            return;

        var today = DateTime.Today;
        DateTime start, end;
        switch (preset)
        {
            case "month":
                start = PersianDateUtil.StartOfMonth(today);
                end = today;
                break;
            case "prevMonth":
                var previous = PersianDateUtil.AddMonths(today, -1);
                start = PersianDateUtil.StartOfMonth(previous);
                end = PersianDateUtil.EndOfMonth(previous);
                break;
            case "quarter":
                start = PersianDateUtil.StartOfQuarter(today);
                end = today;
                break;
            case "year":
                start = PersianDateUtil.StartOfYear(today);
                end = today;
                break;
            default:
                return;
        }

        switch (tab)
        {
            case "TrialTab":
                TrialDatePicker.SelectedDate = end;
                break;
            case "PlTab":
                PlFromPicker.SelectedDate = start;
                PlToPicker.SelectedDate = end;
                break;
            case "BsTab":
                BsDatePicker.SelectedDate = end;
                break;
            case "VatTab":
                VatFromPicker.SelectedDate = start;
                VatToPicker.SelectedDate = end;
                break;
            case "AgingTab":
                AgingDatePicker.SelectedDate = end;
                break;
            case "SalesTab":
                SalesFromPicker.SelectedDate = start;
                SalesToPicker.SelectedDate = end;
                break;
            case "CashTab":
                CashFromPicker.SelectedDate = start;
                CashToPicker.SelectedDate = end;
                break;
            case "GpTab":
                GpFromDatePicker.SelectedDate = start;
                GpToDatePicker.SelectedDate = end;
                await LoadGrossProfitAsync();
                break;
            case "InvProfitTab":
                InvProfitFromPicker.SelectedDate = start;
                InvProfitToPicker.SelectedDate = end;
                await LoadInvoiceProfitAsync();
                break;
            case "CloseYearTab":
                CloseYearDatePicker.SelectedDate = end;
                break;
            case "AuditTab":
                AuditFromPicker.SelectedDate = start;
                AuditToPicker.SelectedDate = end;
                await LoadAuditAsync();
                break;
            case "JournalTab":
                JournalFromPicker.SelectedDate = start;
                JournalToPicker.SelectedDate = end;
                await LoadJournalAsync();
                break;
            case "MonthlyProfitTab":
                MonthlyFromPicker.SelectedDate = start;
                MonthlyToPicker.SelectedDate = end;
                await LoadMonthlyProfitAsync();
                break;
        }
    }

    private async Task LoadJournalAsync()
    {
        try
        {
            if (JournalFromPicker.SelectedDate is not DateTime from || JournalToPicker.SelectedDate is not DateTime to)
                return;
            if (from > to) (from, to) = (to, from);
            var entries = await AppServices.Journals.GetAllAsync(from, to, JournalSearch.Text);
            JournalGrid.ItemsSource = entries;
            JournalCountText.Text = $"{UiFormat.Number(entries.Count)} سند";
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری دفتر روزنامه با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void JournalFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        await LoadJournalAsync();
    }

    private async void JournalSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        await LoadJournalAsync();
    }

    private void JournalGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (JournalGrid.SelectedItem is not JournalEntry entry) return;
        new JournalViewWindow(entry.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void LoadMonthlyProfit_Click(object sender, RoutedEventArgs e) => await LoadMonthlyProfitAsync();

    private async Task LoadMonthlyProfitAsync()
    {
        try
        {
            if (MonthlyFromPicker.SelectedDate is not DateTime from || MonthlyToPicker.SelectedDate is not DateTime to)
                return;
            if (from > to) (from, to) = (to, from);
            var rows = new List<MonthlyProfitRow>();
            var cursor = PersianDateUtil.StartOfMonth(from);
            var guard = 0;
            while (cursor <= to && guard++ < 60)
            {
                var monthStart = cursor < from ? from : cursor;
                var monthEnd = PersianDateUtil.EndOfMonth(cursor);
                if (monthEnd > to) monthEnd = to;
                if (monthStart <= monthEnd)
                {
                    var report = await AppServices.Accounts.GetProfitLossAsync(monthStart, monthEnd);
                    var margin = report.Revenue == 0
                        ? "—"
                        : UiFormat.Percent(Math.Round(report.Profit * 100m / report.Revenue, 1));
                    rows.Add(new MonthlyProfitRow
                    {
                        MonthLabel = $"{PersianDateUtil.Year(cursor):0000}/{PersianDateUtil.Month(cursor):00}",
                        Revenue = report.Revenue,
                        Expenses = report.Expenses,
                        Profit = report.Profit,
                        MarginText = margin
                    });
                }
                cursor = PersianDateUtil.AddMonths(cursor, 1);
            }
            MonthlyProfitGrid.ItemsSource = rows;
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه گزارش سود ماهانه با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private static (DateTime From, DateTime To) PreviousPeriod(DateTime from, DateTime to)
    {
        var days = Math.Max(1, (to - from).Days + 1);
        var previousTo = from.AddDays(-1);
        return (previousTo.AddDays(-(days - 1)), previousTo);
    }

    private static string BuildCompareText(decimal current, decimal previous, out string detail)
    {
        var difference = current - previous;
        var percent = Math.Abs(previous) > 0.009m
            ? Math.Abs(difference) * 100m / Math.Abs(previous)
            : (Math.Abs(current) > 0.009m ? 100m : 0m);
        var percentText = UiFormat.Percent(Math.Round(percent, 1));
        detail = $"دوره قبل: {UiFormat.MoneyWithUnit(previous)}\nتغییر: {UiFormat.MoneyWithUnit(Math.Abs(difference))}";
        return $"نسبت به دوره قبل: {(difference >= 0 ? "▲" : "▼")} {percentText}";
    }

    private async Task LoadTrialAsync()
    {
        try
        {
            var asOf = TrialDatePicker.SelectedDate ?? DateTime.Today;
            _trial = await AppServices.Accounts.GetTrialBalanceAsync(asOf);
            TrialGrid.ItemsSource = _trial;
            var debit = _trial.Sum(x => x.Debit);
            var credit = _trial.Sum(x => x.Credit);
            TrialDebitText.Text = UiFormat.Money(debit);
            TrialCreditText.Text = UiFormat.Money(credit);
            var balanced = Math.Abs(debit - credit) < 0.01m;
            TrialBalanceText.Text = balanced ? "متوازن" : "نامتوازن";
            TrialBalanceText.Foreground = (System.Windows.Media.Brush)FindResource(balanced ? "SuccessBrush" : "DangerBrush");
            TrialCountText.Text = $"{UiFormat.Number(_trial.Count)} حساب";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه تراز آزمایشی با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadProfitLossAsync()
    {
        try
        {
            if (PlFromPicker.SelectedDate is not DateTime from || PlToPicker.SelectedDate is not DateTime to) return;
            if (from > to) (from, to) = (to, from);
            _profitLoss = await AppServices.Accounts.GetProfitLossAsync(from, to);
            _revenueRows = _profitLoss.RevenueAccounts
                .Select(x => new ReportAmountRow { Code = x.Code, Name = x.Name, Amount = x.Credit - x.Debit }).ToList();
            _expenseRows = _profitLoss.ExpenseAccounts
                .Select(x => new ReportAmountRow { Code = x.Code, Name = x.Name, Amount = x.Debit - x.Credit }).ToList();
            RevenueGrid.ItemsSource = _revenueRows;
            ExpenseGrid.ItemsSource = _expenseRows;
            RevenueTotalText.Text = UiFormat.Money(_profitLoss.Revenue);
            ExpenseTotalText.Text = UiFormat.Money(_profitLoss.Expenses);
            var profit = _profitLoss.Revenue - _profitLoss.Expenses;
            ProfitCaptionText.Text = profit >= 0 ? "سود دوره" : "زیان دوره";
            ProfitTotalText.Text = UiFormat.Money(Math.Abs(profit));
            ProfitTotalText.Foreground = (System.Windows.Media.Brush)FindResource(profit >= 0 ? "PrimaryDarkBrush" : "DangerBrush");

            var (previousFrom, previousTo) = PreviousPeriod(from, to);
            var previous = await AppServices.Accounts.GetProfitLossAsync(previousFrom, previousTo);
            var previousProfit = previous.Revenue - previous.Expenses;
            PlCompareText.Text = BuildCompareText(profit, previousProfit, out var plDetail);
            PlCompareText.ToolTip = $"{plDetail}\nبازه قبل: {UiFormat.Date(previousFrom)} تا {UiFormat.Date(previousTo)}";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه صورت سود و زیان با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadBalanceSheetAsync()
    {
        try
        {
            var asOf = BsDatePicker.SelectedDate ?? DateTime.Today;
            _balanceSheet = await AppServices.Accounts.GetBalanceSheetAsync(asOf);
            _balanceRows = new List<ReportAmountRow>();
            _balanceRows.AddRange(_balanceSheet.AssetAccounts.Select(x => new ReportAmountRow
                { Group = "دارایی", Code = x.Code, Name = x.Name, Amount = x.Debit - x.Credit }));
            _balanceRows.AddRange(_balanceSheet.LiabilityAccounts.Select(x => new ReportAmountRow
                { Group = "بدهی", Code = x.Code, Name = x.Name, Amount = x.Credit - x.Debit }));
            _balanceRows.AddRange(_balanceSheet.EquityAccounts.Select(x => new ReportAmountRow
                { Group = "سرمایه", Code = x.Code, Name = x.Name, Amount = x.Credit - x.Debit }));
            BalanceGrid.ItemsSource = _balanceRows;
            BsAssetsText.Text = UiFormat.Money(_balanceSheet.Assets);
            BsLiabilitiesText.Text = UiFormat.Money(_balanceSheet.Liabilities);
            BsEquityText.Text = UiFormat.Money(_balanceSheet.Equity);
            BsProfitText.Text = UiFormat.Money(_balanceSheet.Profit);
            var diff = _balanceSheet.Assets - (_balanceSheet.Liabilities + _balanceSheet.Equity + _balanceSheet.Profit);
            BsBalanceText.Text = Math.Abs(diff) < 0.01m ? "ترازنامه متوازن است" : "اختلاف تراز: " + UiFormat.Money(diff);
            BsBalanceText.Foreground = (System.Windows.Media.Brush)FindResource(Math.Abs(diff) < 0.01m ? "SuccessBrush" : "DangerBrush");
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه ترازنامه با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadVatAsync()
    {
        try
        {
            if (VatFromPicker.SelectedDate is not DateTime from || VatToPicker.SelectedDate is not DateTime to) return;
            if (from > to) (from, to) = (to, from);
            _vatReport = await AppServices.Accounts.GetVatReportAsync(from, to);
            VatGrid.ItemsSource = _vatReport.Rows;
            VatOutputText.Text = UiFormat.Money(_vatReport.OutputTax);
            VatInputText.Text = UiFormat.Money(_vatReport.InputTax);
            VatSalesBaseText.Text = UiFormat.Money(_vatReport.SalesBase);
            var payable = _vatReport.Payable;
            VatPayableCaption.Text = payable >= 0 ? "مالیات قابل پرداخت" : "اعتبار مالیاتی";
            VatPayableText.Text = UiFormat.Money(Math.Abs(payable));
            VatPayableText.Foreground = (System.Windows.Media.Brush)FindResource(payable >= 0 ? "PrimaryDarkBrush" : "SuccessBrush");
            VatCountText.Text = $"{UiFormat.Number(_vatReport.Rows.Count)} سند";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه گزارش مالیات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadAgingAsync()
    {
        try
        {
            var asOf = AgingDatePicker.SelectedDate ?? DateTime.Today;
            _agingReport = await AppServices.Accounts.GetAgingReportAsync(asOf);
            ReceivableAgingGrid.ItemsSource = _agingReport.Receivables;
            PayableAgingGrid.ItemsSource = _agingReport.Payables;
            AgingReceivableText.Text = UiFormat.Money(_agingReport.ReceivableTotal);
            AgingPayableText.Text = UiFormat.Money(_agingReport.PayableTotal);
            AgingNetText.Text = UiFormat.Money(_agingReport.Net);
            AgingNetText.Foreground = (System.Windows.Media.Brush)FindResource(
                _agingReport.Net >= 0 ? "SuccessBrush" : "DangerBrush");
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه گزارش سنی با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadSalesAsync()
    {
        try
        {
            if (SalesFromPicker.SelectedDate is not DateTime from || SalesToPicker.SelectedDate is not DateTime to) return;
            if (from > to) (from, to) = (to, from);
            _salesReport = await AppServices.Accounts.GetSalesReportAsync(from, to);
            SalesByCustomerGrid.ItemsSource = _salesReport.ByCustomer;
            SalesByProductGrid.ItemsSource = _salesReport.ByProduct;
            SalesGrossText.Text = UiFormat.Money(_salesReport.TotalSales);
            SalesReturnsText.Text = UiFormat.Money(_salesReport.TotalReturns);
            SalesNetText.Text = UiFormat.Money(_salesReport.NetSales);
            SalesTaxText.Text = UiFormat.Money(_salesReport.TotalTax);
            SalesInvoiceCountText.Text = $"{UiFormat.Number(_salesReport.InvoiceCount)} فاکتور";

            var (previousFrom, previousTo) = PreviousPeriod(from, to);
            var previous = await AppServices.Accounts.GetSalesReportAsync(previousFrom, previousTo);
            SalesCompareText.Text = BuildCompareText(_salesReport.NetSales, previous.NetSales, out var salesDetail);
            SalesCompareText.ToolTip = $"{salesDetail}\nبازه قبل: {UiFormat.Date(previousFrom)} تا {UiFormat.Date(previousTo)}";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه تحلیل فروش با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadCashFlowAsync()
    {
        try
        {
            if (CashFromPicker.SelectedDate is not DateTime from || CashToPicker.SelectedDate is not DateTime to) return;
            if (from > to) (from, to) = (to, from);
            _cashFlowReport = await AppServices.Accounts.GetCashFlowReportAsync(from, to);
            CashFlowGrid.ItemsSource = _cashFlowReport.Rows;
            CashInflowText.Text = UiFormat.Money(_cashFlowReport.Inflow);
            CashOutflowText.Text = UiFormat.Money(_cashFlowReport.Outflow);
            CashNetText.Text = UiFormat.Money(_cashFlowReport.Net);
            CashNetText.Foreground = (System.Windows.Media.Brush)FindResource(
                _cashFlowReport.Net >= 0 ? "SuccessBrush" : "DangerBrush");
            CashCountText.Text = $"{UiFormat.Number(_cashFlowReport.Rows.Count)} تراکنش";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه جریان نقدی با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadTreasuryAccountsAsync()
    {
        try
        {
            var banks = await AppServices.Treasury.GetBanksAsync();
            var cashboxes = await AppServices.Treasury.GetCashboxesAsync();

            var rows = new List<TreasuryAccountRow>();
            rows.AddRange(banks.Select(bank => new TreasuryAccountRow
            {
                Kind = "bank",
                PrimaryText = bank.BankName,
                SecondaryText = bank.Name,
                AccountNumber = string.IsNullOrWhiteSpace(bank.AccountNumber) ? "—" : bank.AccountNumber,
                Iban = string.IsNullOrWhiteSpace(bank.Iban) ? "—" : bank.Iban,
                Balance = bank.Balance,
                IsActive = bank.IsActive,
                Logo = BankLogoProvider.Get(string.IsNullOrWhiteSpace(bank.BankCode)
                    ? BankCatalog.ResolveCode(bank.BankName)
                    : bank.BankCode)
            }));
            rows.AddRange(cashboxes.Select(cashbox => new TreasuryAccountRow
            {
                Kind = "cashbox",
                PrimaryText = cashbox.Name,
                SecondaryText = string.IsNullOrWhiteSpace(cashbox.Responsible)
                    ? "صندوق نقدی"
                    : "مسئول: " + cashbox.Responsible,
                AccountNumber = "—",
                Iban = "—",
                Balance = cashbox.Balance,
                IsActive = cashbox.IsActive
            }));

            TreasuryAccountsGrid.ItemsSource = rows;
            _treasuryRows = rows;
            TreasuryAccountsGrid.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            TreasuryAccountsEmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            TreasuryAccountsCountText.Text = $"{UiFormat.Number(rows.Count)} حساب";
            TreasuryBankCountText.Text = UiFormat.Number(banks.Count);
            TreasuryBankTotalText.Text = UiFormat.MoneyWithUnit(banks.Sum(x => x.Balance));
            TreasuryCashCountText.Text = UiFormat.Number(cashboxes.Count);
            TreasuryCashTotalText.Text = UiFormat.MoneyWithUnit(cashboxes.Sum(x => x.Balance));
            TreasurySummaryText.Text = $"تا {UiFormat.Date(DateTime.Today)} · {UiFormat.Number(rows.Count)} حساب";
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری فهرست بانک‌ها و صندوق‌ها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async Task LoadClosingsAsync()
    {
        try
        {
            var entries = await AppServices.Journals.GetAllAsync();
            _closings = entries
                .Where(x => x.Source == JournalSource.Closing)
                .OrderByDescending(x => x.EntryDate)
                .ThenByDescending(x => x.Id)
                .ToList();
            var rows = _closings.Select(x => new ClosingRow
            {
                Number = FaText.Digits(x.Number),
                DateText = UiFormat.Date(x.EntryDate),
                Description = FaText.Digits(x.Description ?? ""),
                Amount = x.TotalDebit
            }).ToList();
            ClosingGrid.ItemsSource = rows;
            ClosingGrid.Visibility = rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            ClosingEmptyPanel.Visibility = rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            CloseYearStatusText.Text = rows.Count == 0
                ? "هنوز سال مالی بسته نشده است. با انتخاب تاریخ پایان سال، حساب‌های درآمد و هزینه را به سود و زیان انباشته منتقل کنید."
                : FaText.Digits($"آخرین بستن سال مالی: {rows[0].DateText} — سند {rows[0].Number}");
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری سابقه بستن سال مالی ناموفق بود:\n" + ex.Message);
        }
    }

    private async Task LoadAuditAsync()
    {
        try
        {
            var from = AuditFromPicker.SelectedDate;
            var to = AuditToPicker.SelectedDate;
            if (from is DateTime f && to is DateTime t && f > t) (from, to) = (t, f);
            _audit = await AppServices.Audit.GetAsync(from, to, FaText.NormalizeDigits(AuditSearchBox.Text ?? ""));
            AuditGrid.ItemsSource = _audit;
            AuditGrid.Visibility = _audit.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            AuditEmptyPanel.Visibility = _audit.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری رویدادها ناموفق بود:\n" + ex.Message);
        }
    }

    private async void AuditFilter_Click(object sender, RoutedEventArgs e) => await LoadAuditAsync();

    private async void CloseYear_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageAccounting)) return;
        var date = CloseYearDatePicker.SelectedDate ?? DateTime.Today;
        if (!UiMessage.Confirm(
                $"سال مالی تا تاریخ {UiFormat.Date(date)} بسته شود؟\n" +
                "این عملیات یک سند اختتامیه ثبت می‌کند که از دفتر روزنامه قابل برگشت است."))
            return;

        try
        {
            var result = await AppServices.Accounts.CloseYearAsync(date);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "بستن سال مالی ناموفق بود.");
                return;
            }
            UiMessage.Info("سال مالی با موفقیت بسته شد و سند اختتامیه ثبت گردید.", "بستن سال مالی");
            await AppServices.Audit.LogAsync("بستن سال", "year", result.Value,
                $"سال مالی تا {UiFormat.Date(date)} بسته شد.");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بستن سال مالی با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void TrialDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadTrialAsync(); }
    private async void PlDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadProfitLossAsync(); }
    private async void BsDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadBalanceSheetAsync(); }
    private async void VatDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadVatAsync(); }
    private async void AgingDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadAgingAsync(); }
    private async void SalesDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadSalesAsync(); }
    private async void CashDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadCashFlowAsync(); }

    private void PrintTrial_Click(object sender, RoutedEventArgs e)
    {
        if (_trial.Count == 0) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        var doc = ReportDocumentBuilder.TrialBalance(TrialDatePicker.SelectedDate ?? DateTime.Today, _trial,
            _trial.Sum(x => x.Debit), _trial.Sum(x => x.Credit));
        new PrintPreviewWindow(doc, "تراز آزمایشی") { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ExportTrialExcel_Click(object sender, RoutedEventArgs e) => ExportTrial("xlsx");
    private void ExportTrialPdf_Click(object sender, RoutedEventArgs e) => ExportTrial("pdf");
    private void ExportTrialCsv_Click(object sender, RoutedEventArgs e) => ExportTrial("csv");

    private void ExportTrial(string kind)
    {
        if (_trial.Count == 0) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("تراز-آزمایشی", kind);
        if (path is null) return;

        var asOf = TrialDatePicker.SelectedDate ?? DateTime.Today;
        var headers = new[] { "کد حساب", "نام حساب", "نوع", "بدهکار", "بستانکار" };
        var rows = _trial.Select(x => (IReadOnlyList<string>)new List<string>
        {
            x.Code, x.Name, x.TypeName, UiFormat.Money(x.Debit), UiFormat.Money(x.Credit)
        }).ToList();
        rows.Add(new List<string>
        {
            "", "جمع کل", "", UiFormat.Money(_trial.Sum(x => x.Debit)), UiFormat.Money(_trial.Sum(x => x.Credit))
        });

        RunExport(kind, path, "تراز آزمایشی", "تراز آزمایشی", "تا تاریخ " + UiFormat.Date(asOf), headers, rows);
    }

    private void PrintPl_Click(object sender, RoutedEventArgs e)
    {
        if (_profitLoss is null) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        var doc = ReportDocumentBuilder.ProfitLoss(_profitLoss);
        new PrintPreviewWindow(doc, "صورت سود و زیان") { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ExportPlExcel_Click(object sender, RoutedEventArgs e) => ExportPl("xlsx");
    private void ExportPlPdf_Click(object sender, RoutedEventArgs e) => ExportPl("pdf");
    private void ExportPlCsv_Click(object sender, RoutedEventArgs e) => ExportPl("csv");

    private void ExportPl(string kind)
    {
        if (_profitLoss is null) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("صورت-سود-و-زیان", kind);
        if (path is null) return;

        var headers = new[] { "بخش", "کد", "حساب", "مبلغ" };
        var rows = new List<IReadOnlyList<string>>();
        rows.AddRange(_revenueRows.Select(x => Row("درآمد", x.Code, x.Name, x.Amount)));
        rows.AddRange(_expenseRows.Select(x => Row("هزینه", x.Code, x.Name, x.Amount)));
        rows.Add(Row("", "", "جمع درآمدها", _profitLoss.Revenue));
        rows.Add(Row("", "", "جمع هزینه‌ها", _profitLoss.Expenses));
        var profit = _profitLoss.Revenue - _profitLoss.Expenses;
        rows.Add(Row("", "", profit >= 0 ? "سود دوره" : "زیان دوره", Math.Abs(profit)));

        var subtitle = $"از {UiFormat.Date(_profitLoss.FromDate)} تا {UiFormat.Date(_profitLoss.ToDate)}";
        RunExport(kind, path, "سود و زیان", "صورت سود و زیان", subtitle, headers, rows);
    }

    private void PrintBs_Click(object sender, RoutedEventArgs e)
    {
        if (_balanceSheet is null) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        var doc = ReportDocumentBuilder.BalanceSheet(_balanceSheet);
        new PrintPreviewWindow(doc, "ترازنامه") { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ExportBsExcel_Click(object sender, RoutedEventArgs e) => ExportBs("xlsx");
    private void ExportBsPdf_Click(object sender, RoutedEventArgs e) => ExportBs("pdf");
    private void ExportBsCsv_Click(object sender, RoutedEventArgs e) => ExportBs("csv");

    private void ExportBs(string kind)
    {
        if (_balanceSheet is null) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("ترازنامه", kind);
        if (path is null) return;

        var headers = new[] { "بخش", "کد", "حساب", "مبلغ" };
        var rows = _balanceRows
            .Select(x => Row(x.Group, x.Code, x.Name, x.Amount))
            .Cast<IReadOnlyList<string>>()
            .ToList();
        rows.Add(Row("", "", "جمع دارایی‌ها", _balanceSheet.Assets));
        rows.Add(Row("", "", "جمع بدهی‌ها", _balanceSheet.Liabilities));
        rows.Add(Row("", "", "جمع سرمایه", _balanceSheet.Equity));
        rows.Add(Row("", "", _balanceSheet.Profit >= 0 ? "سود دوره" : "زیان دوره", Math.Abs(_balanceSheet.Profit)));

        var subtitle = "در تاریخ " + UiFormat.Date(_balanceSheet.AsOfDate);
        RunExport(kind, path, "ترازنامه", "ترازنامه", subtitle, headers, rows);
    }

    private void PrintVat_Click(object sender, RoutedEventArgs e)
    {
        if (_vatReport is null || _vatReport.Rows.Count == 0) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        var doc = ReportDocumentBuilder.Vat(_vatReport);
        new PrintPreviewWindow(doc, "گزارش مالیات بر ارزش افزوده") { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ExportVatExcel_Click(object sender, RoutedEventArgs e) => ExportVat("xlsx");
    private void ExportVatPdf_Click(object sender, RoutedEventArgs e) => ExportVat("pdf");
    private void ExportVatCsv_Click(object sender, RoutedEventArgs e) => ExportVat("csv");

    private void ExportVat(string kind)
    {
        if (_vatReport is null || _vatReport.Rows.Count == 0) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("مالیات-ارزش-افزوده", kind);
        if (path is null) return;

        var headers = new[] { "تاریخ", "شماره", "نوع", "طرف حساب", "مبلغ پایه", "مالیات" };
        var rows = _vatReport.Rows.Select(x => (IReadOnlyList<string>)new List<string>
        {
            x.DateText, x.Number, x.TypeName, x.PartyName ?? "", UiFormat.Money(x.BaseAmount), UiFormat.Money(x.SignedTax)
        }).ToList();
        rows.Add(new List<string> { "", "", "", "مالیات فروش (خروجی)", "", UiFormat.Money(_vatReport.OutputTax) });
        rows.Add(new List<string> { "", "", "", "مالیات خرید (ورودی)", "", UiFormat.Money(_vatReport.InputTax) });
        rows.Add(new List<string>
        {
            "", "", "", _vatReport.Payable >= 0 ? "مالیات قابل پرداخت" : "اعتبار مالیاتی", "",
            UiFormat.Money(Math.Abs(_vatReport.Payable))
        });

        var subtitle = $"از {UiFormat.Date(_vatReport.FromDate)} تا {UiFormat.Date(_vatReport.ToDate)}";
        RunExport(kind, path, "مالیات ارزش افزوده", "گزارش مالیات بر ارزش افزوده", subtitle, headers, rows);
    }

    private void PrintAging_Click(object sender, RoutedEventArgs e)
    {
        var rows = AgingExportRows();
        PrintTable("گزارش سنی مطالبات و بدهی‌ها",
            "در تاریخ " + UiFormat.Date(_agingReport?.AsOfDate ?? DateTime.Today),
            new[] { "نوع", "طرف حساب", "جاری", "۱ تا ۳۰", "۳۱ تا ۶۰", "۶۱ تا ۹۰", "بیش از ۹۰", "جمع" }, rows);
    }

    private void ExportAgingExcel_Click(object sender, RoutedEventArgs e) => ExportAging("xlsx");
    private void ExportAgingPdf_Click(object sender, RoutedEventArgs e) => ExportAging("pdf");
    private void ExportAgingCsv_Click(object sender, RoutedEventArgs e) => ExportAging("csv");

    private void ExportAging(string kind)
    {
        var rows = AgingExportRows();
        if (rows.Count == 0) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("گزارش-سنی", kind);
        if (path is null) return;
        var subtitle = "در تاریخ " + UiFormat.Date(_agingReport?.AsOfDate ?? DateTime.Today);
        RunExport(kind, path, "گزارش سنی", "گزارش سنی مطالبات و بدهی‌ها", subtitle,
            new[] { "نوع", "طرف حساب", "جاری", "۱ تا ۳۰", "۳۱ تا ۶۰", "۶۱ تا ۹۰", "بیش از ۹۰", "جمع" }, rows);
    }

    private List<IReadOnlyList<string>> AgingExportRows()
    {
        if (_agingReport is null) return new List<IReadOnlyList<string>>();
        var rows = new List<IReadOnlyList<string>>();
        rows.AddRange(_agingReport.Receivables.Select(x => (IReadOnlyList<string>)new List<string>
        {
            "مطالبات", x.PartyName, UiFormat.Money(x.Current), UiFormat.Money(x.Days1To30),
            UiFormat.Money(x.Days31To60), UiFormat.Money(x.Days61To90), UiFormat.Money(x.Over90),
            UiFormat.Money(x.Total)
        }));
        rows.AddRange(_agingReport.Payables.Select(x => (IReadOnlyList<string>)new List<string>
        {
            "بدهی", x.PartyName, UiFormat.Money(x.Current), UiFormat.Money(x.Days1To30),
            UiFormat.Money(x.Days31To60), UiFormat.Money(x.Days61To90), UiFormat.Money(x.Over90),
            UiFormat.Money(x.Total)
        }));
        if (rows.Count > 0)
        {
            rows.Add(new List<string>
            {
                "", "جمع کل", "", "", "", "", "",
                UiFormat.Money(_agingReport.ReceivableTotal + _agingReport.PayableTotal)
            });
        }
        return rows;
    }

    private void PrintSales_Click(object sender, RoutedEventArgs e)
    {
        if (_salesReport is null) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        PrintTable("تحلیل فروش",
            $"از {UiFormat.Date(_salesReport.FromDate)} تا {UiFormat.Date(_salesReport.ToDate)}",
            new[] { "بخش", "نام", "تعداد", "فروش خالص", "مالیات" }, SalesExportRows());
    }

    private void ExportSalesExcel_Click(object sender, RoutedEventArgs e) => ExportSales("xlsx");
    private void ExportSalesPdf_Click(object sender, RoutedEventArgs e) => ExportSales("pdf");
    private void ExportSalesCsv_Click(object sender, RoutedEventArgs e) => ExportSales("csv");

    private void ExportSales(string kind)
    {
        if (_salesReport is null) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("تحلیل-فروش", kind);
        if (path is null) return;
        var subtitle = $"از {UiFormat.Date(_salesReport.FromDate)} تا {UiFormat.Date(_salesReport.ToDate)}";
        RunExport(kind, path, "تحلیل فروش", "تحلیل فروش", subtitle,
            new[] { "بخش", "نام", "تعداد", "فروش خالص", "مالیات" }, SalesExportRows());
    }

    private List<IReadOnlyList<string>> SalesExportRows()
    {
        if (_salesReport is null) return new List<IReadOnlyList<string>>();
        var rows = new List<IReadOnlyList<string>>();
        rows.AddRange(_salesReport.ByCustomer.Select(x => (IReadOnlyList<string>)new List<string>
        {
            "مشتری", x.Name, UiFormat.Number(x.Quantity), UiFormat.Money(x.NetAmount), UiFormat.Money(x.Tax)
        }));
        rows.AddRange(_salesReport.ByProduct.Select(x => (IReadOnlyList<string>)new List<string>
        {
            "کالا/خدمت", x.Name, UiFormat.Number(x.Quantity), UiFormat.Money(x.NetAmount), UiFormat.Money(x.Tax)
        }));
        rows.Add(new List<string>
        {
            "", "جمع فروش خالص", "", UiFormat.Money(_salesReport.NetSales), UiFormat.Money(_salesReport.TotalTax)
        });
        return rows;
    }

    private void PrintCash_Click(object sender, RoutedEventArgs e)
    {
        if (_cashFlowReport is null) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        PrintTable("جریان نقدی",
            $"از {UiFormat.Date(_cashFlowReport.FromDate)} تا {UiFormat.Date(_cashFlowReport.ToDate)}",
            new[] { "تاریخ", "شماره", "طرف حساب", "صندوق/بانک", "شرح", "دریافت", "پرداخت" }, CashExportRows());
    }

    private void ExportCashExcel_Click(object sender, RoutedEventArgs e) => ExportCash("xlsx");
    private void ExportCashPdf_Click(object sender, RoutedEventArgs e) => ExportCash("pdf");
    private void ExportCashCsv_Click(object sender, RoutedEventArgs e) => ExportCash("csv");

    private void ExportCash(string kind)
    {
        if (_cashFlowReport is null) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("جریان-نقدی", kind);
        if (path is null) return;
        var subtitle = $"از {UiFormat.Date(_cashFlowReport.FromDate)} تا {UiFormat.Date(_cashFlowReport.ToDate)}";
        RunExport(kind, path, "جریان نقدی", "جریان نقدی", subtitle,
            new[] { "تاریخ", "شماره", "طرف حساب", "صندوق/بانک", "شرح", "دریافت", "پرداخت" }, CashExportRows());
    }

    private List<IReadOnlyList<string>> CashExportRows()
    {
        if (_cashFlowReport is null) return new List<IReadOnlyList<string>>();
        var rows = _cashFlowReport.Rows.Select(x => (IReadOnlyList<string>)new List<string>
        {
            x.DateText, x.Number, x.PartyName, x.AccountName, x.Description,
            x.Inflow == 0 ? "" : UiFormat.Money(x.Inflow), x.Outflow == 0 ? "" : UiFormat.Money(x.Outflow)
        }).ToList();
        rows.Add(new List<string>
        {
            "", "", "", "", "جمع", UiFormat.Money(_cashFlowReport.Inflow), UiFormat.Money(_cashFlowReport.Outflow)
        });
        return rows;
    }

    private void PrintTreasury_Click(object sender, RoutedEventArgs e) => PrintTable("بانک‌ها و صندوق‌ها",
        "موجودی‌ها بر پایه اسناد ثبت‌شده · تا " + UiFormat.Date(DateTime.Today),
        new[] { "نوع", "بانک / حساب", "عنوان حساب", "شماره حساب", "شبا", "موجودی", "وضعیت" },
        TreasuryExportRows());

    private void ExportTreasuryExcel_Click(object sender, RoutedEventArgs e) => ExportTreasury("xlsx");
    private void ExportTreasuryPdf_Click(object sender, RoutedEventArgs e) => ExportTreasury("pdf");
    private void ExportTreasuryCsv_Click(object sender, RoutedEventArgs e) => ExportTreasury("csv");

    private void ExportTreasury(string kind)
    {
        if (_treasuryRows.Count == 0) { UiMessage.Info("گزارشی برای خروجی وجود ندارد."); return; }
        var path = FileExportService.AskSavePath("بانک‌ها-و-صندوق‌ها", kind);
        if (path is null) return;
        RunExport(kind, path, "بانک‌ها و صندوق‌ها", "بانک‌ها و صندوق‌ها",
            "موجودی‌ها بر پایه اسناد ثبت‌شده · تا " + UiFormat.Date(DateTime.Today),
            new[] { "نوع", "بانک / حساب", "عنوان حساب", "شماره حساب", "شبا", "موجودی", "وضعیت" },
            TreasuryExportRows());
    }

    private List<IReadOnlyList<string>> TreasuryExportRows()
    {
        var rows = _treasuryRows.Select(x => (IReadOnlyList<string>)new List<string>
        {
            x.KindName, x.PrimaryText, x.SecondaryText, x.AccountNumber, x.Iban,
            UiFormat.Money(x.Balance), x.IsActive ? "فعال" : "غیرفعال"
        }).ToList();
        if (rows.Count > 0)
            rows.Add(new List<string>
            {
                "", "جمع", "", "", "", UiFormat.Money(_treasuryRows.Sum(x => x.Balance)), ""
            });
        return rows;
    }

    private void PrintTable(string title, string subtitle, IReadOnlyList<string> headers,
        List<IReadOnlyList<string>> rows)
    {
        if (rows.Count == 0) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        var doc = ReportDocumentBuilder.Tabular(title, subtitle, headers, rows);
        new PrintPreviewWindow(doc, title) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private static IReadOnlyList<string> Row(string group, string code, string name, decimal amount) =>
        new[] { group, code, name, UiFormat.Money(amount) };

    private void TreasuryAccountsGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (TreasuryAccountsGrid.SelectedItem is null) return;
        AppServices.Navigate("treasury");
    }
    private void AgingGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid || grid.SelectedItem is not AgingRow row) return;
        new PartyStatementWindow(row.PartyId) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void SalesCustomerGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid || grid.SelectedItem is not SalesReportRow row || row.Id <= 0) return;
        new PartyStatementWindow(row.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void SalesProductGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is not DataGrid grid || grid.SelectedItem is not SalesReportRow row || row.Id <= 0) return;
        new ProductStatementWindow(row.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    private async void LoadGrossProfit_Click(object sender, RoutedEventArgs e) => await LoadGrossProfitAsync();

    private async Task LoadGrossProfitAsync()
    {
        try
        {
            var from = GpFromDatePicker.SelectedDate ?? DateTime.Today.AddMonths(-1);
            var to = GpToDatePicker.SelectedDate ?? DateTime.Today;
            _grossProfit = await AppServices.Accounts.GetGrossProfitReportAsync(from, to);
            GrossProfitGrid.ItemsSource = _grossProfit.Rows;
            GrossProfitGrid.Visibility = _grossProfit.Rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            GrossProfitEmpty.Visibility = _grossProfit.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            GpRevenueText.Text = UiFormat.MoneyWithUnit(_grossProfit.TotalRevenue);
            GpCogsText.Text = UiFormat.MoneyWithUnit(_grossProfit.TotalCogs);
            GpProfitText.Text = UiFormat.MoneyWithUnit(_grossProfit.TotalProfit);
            var margin = _grossProfit.TotalRevenue == 0 ? 0 : Math.Round(_grossProfit.TotalProfit * 100m / _grossProfit.TotalRevenue, 1);
            GpMarginText.Text = UiFormat.Percent(margin);
            GpCountText.Text = UiFormat.Number(_grossProfit.Rows.Count) + " کالا";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه گزارش سود ناخالص ناموفق بود:\n" + ex.Message);
        }
    }

    private void GrossProfitGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (GrossProfitGrid.SelectedItem is not GrossProfitRow row || row.ProductId <= 0) return;
        new ProductStatementWindow(row.ProductId) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void PrintGp_Click(object sender, RoutedEventArgs e)
    {
        if (_grossProfit is null) { UiMessage.Info("ابتدا گزارش را محاسبه کنید."); return; }
        PrintTable("سود ناخالص کالا", $"از {UiFormat.Date(_grossProfit.FromDate)} تا {UiFormat.Date(_grossProfit.ToDate)}",
            new[] { "کالا", "تعداد", "فروش خالص", "بهای تمام‌شده", "سود ناخالص", "حاشیه ٪" }, GrossProfitRows());
    }

    private void ExportGpExcel_Click(object sender, RoutedEventArgs e) => ExportGp("xlsx");
    private void ExportGpPdf_Click(object sender, RoutedEventArgs e) => ExportGp("pdf");
    private void ExportGpCsv_Click(object sender, RoutedEventArgs e) => ExportGp("csv");

    private void ExportGp(string kind)
    {
        if (_grossProfit is null) { UiMessage.Info("ابتدا گزارش را محاسبه کنید."); return; }
        var path = FileExportService.AskSavePath("سود-ناخالص-کالا", kind);
        if (path is null) return;
        RunExport(kind, path, "سود ناخالص کالا", "گزارش سود ناخالص کالا",
            $"از {UiFormat.Date(_grossProfit.FromDate)} تا {UiFormat.Date(_grossProfit.ToDate)}",
            new[] { "کالا", "تعداد", "فروش خالص", "بهای تمام‌شده", "سود ناخالص", "حاشیه ٪" }, GrossProfitRows());
    }

    private List<IReadOnlyList<string>> GrossProfitRows()
    {
        var rows = _grossProfit?.Rows.Select(x => (IReadOnlyList<string>)new List<string>
        {
            x.ProductName, UiFormat.Number(x.Quantity, "N2"), UiFormat.Money(x.Revenue), UiFormat.Money(x.Cogs),
            UiFormat.Money(x.GrossProfit), UiFormat.Number(x.MarginPercent, "N1")
        }).ToList() ?? new List<IReadOnlyList<string>>();
        if (_grossProfit is not null && rows.Count > 0)
            rows.Add(new List<string> { "جمع", "", UiFormat.Money(_grossProfit.TotalRevenue), UiFormat.Money(_grossProfit.TotalCogs), UiFormat.Money(_grossProfit.TotalProfit), "" });
        return rows;
    }

    private async void LoadInvoiceProfit_Click(object sender, RoutedEventArgs e) => await LoadInvoiceProfitAsync();

    private async Task LoadInvoiceProfitAsync()
    {
        try
        {
            var from = InvProfitFromPicker.SelectedDate ?? DateTime.Today.AddMonths(-1);
            var to = InvProfitToPicker.SelectedDate ?? DateTime.Today;
            if (from > to) (from, to) = (to, from);
            _invoiceProfit = await AppServices.Accounts.GetInvoiceProfitReportAsync(from, to);
            InvoiceProfitGrid.ItemsSource = _invoiceProfit.Rows;
            InvoiceProfitGrid.Visibility = _invoiceProfit.Rows.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            InvoiceProfitEmpty.Visibility = _invoiceProfit.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            InvProfitRevenueText.Text = UiFormat.MoneyWithUnit(_invoiceProfit.TotalRevenue);
            InvProfitCogsText.Text = UiFormat.MoneyWithUnit(_invoiceProfit.TotalCogs);
            InvProfitProfitText.Text = UiFormat.MoneyWithUnit(_invoiceProfit.TotalProfit);
            InvProfitMarginText.Text = UiFormat.Percent(_invoiceProfit.MarginPercent);
            InvProfitCountText.Text = UiFormat.Number(_invoiceProfit.Rows.Count) + " فاکتور";
        }
        catch (Exception ex)
        {
            UiMessage.Error("محاسبه گزارش سود به تفکیک فاکتور ناموفق بود:\n" + ex.Message);
        }
    }

    private void InvoiceProfitGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (InvoiceProfitGrid.SelectedItem is not InvoiceProfitRow row || row.InvoiceId <= 0) return;
        new InvoiceEditorWindow(row.InvoiceId) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void PrintInvProfit_Click(object sender, RoutedEventArgs e)
    {
        if (_invoiceProfit is null) { UiMessage.Info("ابتدا گزارش را محاسبه کنید."); return; }
        PrintTable("سود به تفکیک فاکتور", $"از {UiFormat.Date(_invoiceProfit.FromDate)} تا {UiFormat.Date(_invoiceProfit.ToDate)}",
            new[] { "شماره فاکتور", "تاریخ", "نوع", "طرف حساب", "فروش خالص", "بهای تمام‌شده", "سود ناخالص", "حاشیه ٪" }, InvoiceProfitRows());
    }

    private void ExportInvProfitExcel_Click(object sender, RoutedEventArgs e) => ExportInvProfit("xlsx");
    private void ExportInvProfitPdf_Click(object sender, RoutedEventArgs e) => ExportInvProfit("pdf");
    private void ExportInvProfitCsv_Click(object sender, RoutedEventArgs e) => ExportInvProfit("csv");

    private void ExportInvProfit(string kind)
    {
        if (_invoiceProfit is null) { UiMessage.Info("ابتدا گزارش را محاسبه کنید."); return; }
        var path = FileExportService.AskSavePath("سود-به-تفکیک-فاکتور", kind);
        if (path is null) return;
        RunExport(kind, path, "سود به تفکیک فاکتور", "گزارش سود به تفکیک فاکتور",
            $"از {UiFormat.Date(_invoiceProfit.FromDate)} تا {UiFormat.Date(_invoiceProfit.ToDate)}",
            new[] { "شماره فاکتور", "تاریخ", "نوع", "طرف حساب", "فروش خالص", "بهای تمام‌شده", "سود ناخالص", "حاشیه ٪" }, InvoiceProfitRows());
    }

    private List<IReadOnlyList<string>> InvoiceProfitRows()
    {
        var rows = _invoiceProfit?.Rows.Select(x => (IReadOnlyList<string>)new List<string>
        {
            x.Number, UiFormat.Date(x.InvoiceDate), x.TypeName, x.PartyName,
            UiFormat.Money(x.Revenue), UiFormat.Money(x.Cogs), UiFormat.Money(x.GrossProfit),
            UiFormat.Number(x.MarginPercent, "N1")
        }).ToList() ?? new List<IReadOnlyList<string>>();
        if (_invoiceProfit is not null && rows.Count > 0)
            rows.Add(new List<string>
            {
                "جمع", "", "", "", UiFormat.Money(_invoiceProfit.TotalRevenue), UiFormat.Money(_invoiceProfit.TotalCogs),
                UiFormat.Money(_invoiceProfit.TotalProfit), UiFormat.Number(_invoiceProfit.MarginPercent, "N1")
            });
        return rows;
    }
    private static void RunExport(string kind, string path, string sheetName, string title, string subtitle,
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        try
        {
            if (kind == "pdf")
                FileExportService.SavePdf(path, title, subtitle, headers, rows);
            else if (kind == "csv")
                FileExportService.SaveCsv(path, title, subtitle, headers, rows);
            else
                FileExportService.SaveExcel(path, sheetName, title, subtitle, headers, rows);
            UiMessage.Info("گزارش با موفقیت ذخیره شد:\n" + path, "خروجی گزارش");
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره گزارش ناموفق بود:\n" + ex.Message);
        }
    }
}

public sealed class ReportAmountRow
{
    public string Group { get; set; } = "";
    public string Code { get; set; } = "";
    public string Name { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class ClosingRow
{
    public string Number { get; set; } = "";
    public string DateText { get; set; } = "";
    public string Description { get; set; } = "";
    public decimal Amount { get; set; }
}

public sealed class MonthlyProfitRow
{
    public string MonthLabel { get; set; } = "";
    public decimal Revenue { get; set; }
    public decimal Expenses { get; set; }
    public decimal Profit { get; set; }
    public string MarginText { get; set; } = "";
}

public sealed class TreasuryAccountRow
{
    public string Kind { get; set; } = "bank";
    public string KindName => Kind == "bank" ? "بانک" : "صندوق";
    public string IconText => Kind == "bank" ? "ب" : "ص";
    public string PrimaryText { get; set; } = "";
    public string SecondaryText { get; set; } = "";
    public string AccountNumber { get; set; } = "—";
    public string Iban { get; set; } = "—";
    public decimal Balance { get; set; }
    public bool IsActive { get; set; }
    public System.Windows.Media.ImageSource? Logo { get; set; }
}
