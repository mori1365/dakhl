using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Views;

public partial class DashboardView : UserControl, IRefreshablePage
{
    private List<Invoice> _recentInvoices = new();

    public DashboardView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        var data = await AppServices.Dashboard.GetAsync();
        var persian = new PersianCalendar();
        var yearStart = persian.ToDateTime(persian.GetYear(DateTime.Today), 1, 1, 0, 0, 0, 0);
        var profitLoss = await AppServices.Accounts.GetProfitLossAsync(yearStart, DateTime.Today);

        KpiSales.Value = UiFormat.Money(data.TodaySales);
        KpiSales.Caption = $"فروش این ماه: {UiFormat.Money(data.MonthSales)} تومان";

        KpiReceivable.Value = UiFormat.Money(data.TotalReceivable);
        KpiReceivable.Caption = $"بدهی به تامین‌کنندگان: {UiFormat.Money(data.TotalPayable)} تومان";

        KpiCash.Value = UiFormat.Money(data.CashBalance + data.BankBalance);
        KpiCash.Caption = $"بانک {UiFormat.Money(data.BankBalance)} · صندوق {UiFormat.Money(data.CashBalance)}";

        KpiProfit.Value = UiFormat.Money(profitLoss.Profit);
        KpiProfit.Caption = $"هزینه این ماه: {UiFormat.Money(data.MonthExpenses)} تومان";

        var total = Math.Max(1m, data.CashBalance + data.BankBalance);
        BankBar.Maximum = (double)total;
        BankBar.Value = (double)data.BankBalance;
        CashBar.Maximum = (double)total;
        CashBar.Value = (double)data.CashBalance;
        BankAmountText.Text = UiFormat.MoneyWithUnit(data.BankBalance);
        CashAmountText.Text = UiFormat.MoneyWithUnit(data.CashBalance);

        PendingChequeText.Text = $"{UiFormat.Number(data.PendingChequesCount)} فقره · {UiFormat.Money(data.PendingChequesAmount)} تومان";
        OverdueInstallmentText.Text = $"{UiFormat.Number(data.OverdueInstallmentsCount)} قسط · {UiFormat.Money(data.OverdueInstallmentsAmount)} تومان";

        BuildChart(data);
        BuildInvoices(data);
        BuildInstallments(data);
    }

    private void BuildChart(DashboardData data)
    {
        var points = data.MonthlySales.Select(p => new ChartPoint
        {
            Label = p.Label,
            Sales = p.Sales,
            Purchases = p.Purchases,
            SalesText = $"فروش: {UiFormat.MoneyWithUnit(p.Sales)}",
            PurchaseText = $"خرید: {UiFormat.MoneyWithUnit(p.Purchases)}"
        }).ToList();

        var max = points.Count == 0 ? 0 : points.Max(p => Math.Max(p.Sales, p.Purchases));
        foreach (var point in points)
        {
            point.SalesHeight = max == 0 ? 2 : Math.Max(2, (double)(point.Sales / max) * 150);
            point.PurchaseHeight = max == 0 ? 2 : Math.Max(2, (double)(point.Purchases / max) * 150);
        }

        ChartItems.ItemsSource = points;
        ChartEmptyText.Visibility = points.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ChartMaxText.Text = $"{UiFormat.Money(max)} تومان";

        var salesSum = points.Sum(p => p.Sales);
        var purchaseSum = points.Sum(p => p.Purchases);
        ChartSummaryText.Text = $"جمع فروش دوره: {UiFormat.Money(salesSum)} تومان  ·  جمع خرید: {UiFormat.Money(purchaseSum)} تومان";
    }

    private void BuildInvoices(DashboardData data)
    {
        _recentInvoices = data.RecentInvoices;
        RecentInvoicesGrid.ItemsSource = data.RecentInvoices;
        InvoicesEmptyText.Visibility = data.RecentInvoices.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BuildInstallments(DashboardData data)
    {
        var items = data.UpcomingInstallments.Take(5).ToList();
        UpcomingInstallmentsList.ItemsSource = items;
        InstallmentsEmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void RecentInvoicesGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (RecentInvoicesGrid.SelectedItem is not Invoice invoice) return;
        var dialog = new InvoiceEditorWindow(invoice.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Invoices_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("invoices");
    private void Cheques_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("cheques");
    private void Installments_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("installments");

    private sealed class ChartPoint
    {
        public string Label { get; set; } = "";
        public decimal Sales { get; set; }
        public decimal Purchases { get; set; }
        public double SalesHeight { get; set; }
        public double PurchaseHeight { get; set; }
        public string SalesText { get; set; } = "";
        public string PurchaseText { get; set; } = "";
    }
}
