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

    public ReportsView()
    {
        InitializeComponent();
        TrialDatePicker.SelectedDate = DateTime.Today;
        BsDatePicker.SelectedDate = DateTime.Today;
        var yearStart = new DateTime(PersianDateUtil.Year(DateTime.Today), 1, 1);
        PlFromPicker.SelectedDate = yearStart;
        PlToPicker.SelectedDate = DateTime.Today;
    }

    public async Task RefreshAsync()
    {
        await Task.WhenAll(LoadTrialAsync(), LoadProfitLossAsync(), LoadBalanceSheetAsync());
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

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private async void LoadTrial_Click(object sender, RoutedEventArgs e) => await LoadTrialAsync();
    private async void LoadProfitLoss_Click(object sender, RoutedEventArgs e) => await LoadProfitLossAsync();
    private async void LoadBalanceSheet_Click(object sender, RoutedEventArgs e) => await LoadBalanceSheetAsync();
    private async void TrialDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadTrialAsync(); }
    private async void PlDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadProfitLossAsync(); }
    private async void BsDate_Changed(object sender, SelectionChangedEventArgs e) { if (IsLoaded) await LoadBalanceSheetAsync(); }

    private void PrintTrial_Click(object sender, RoutedEventArgs e)
    {
        if (_trial.Count == 0) { UiMessage.Info("گزارشی برای چاپ وجود ندارد."); return; }
        var doc = ReportDocumentBuilder.TrialBalance(TrialDatePicker.SelectedDate ?? DateTime.Today, _trial,
            _trial.Sum(x => x.Debit), _trial.Sum(x => x.Credit));
        new PrintPreviewWindow(doc, "تراز آزمایشی") { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void ExportTrialExcel_Click(object sender, RoutedEventArgs e) => ExportTrial("xlsx");
    private void ExportTrialPdf_Click(object sender, RoutedEventArgs e) => ExportTrial("pdf");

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

    private static IReadOnlyList<string> Row(string group, string code, string name, decimal amount) =>
        new[] { group, code, name, UiFormat.Money(amount) };

    private static void RunExport(string kind, string path, string sheetName, string title, string subtitle,
        IReadOnlyList<string> headers, IReadOnlyList<IReadOnlyList<string>> rows)
    {
        try
        {
            if (kind == "pdf")
                FileExportService.SavePdf(path, title, subtitle, headers, rows);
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
