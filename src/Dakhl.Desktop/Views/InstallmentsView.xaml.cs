using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class InstallmentsView : UserControl, IRefreshablePage
{
    private List<InstallmentPlan> _all = new();

    public InstallmentsView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        try
        {
            _all = await AppServices.Installments.GetPlansAsync();
            var summary = await AppServices.Installments.GetSummaryAsync();
            ReceivableText.Text = UiFormat.Money(summary.TotalReceivable);
            OverdueText.Text = UiFormat.Money(summary.OverdueAmount);
            ActivePlansText.Text = UiFormat.Number(summary.ActivePlans);
            PaidCountText.Text = UiFormat.Number(summary.PaidInstallments);
            PendingCountText.Text = $"در انتظار: {UiFormat.Number(summary.PendingInstallments)}";
            ApplyFilter();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اقساط با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void ApplyFilter()
    {
        if (PlansGrid is null || EmptyPanel is null) return;

        var search = FaText.NormalizeDigits(Search.Text?.Trim() ?? "");
        var status = StatusFilter.SelectedItem is ComboBoxItem { Tag: string st } && int.TryParse(st, out var s) ? s : 0;

        var filtered = _all
            .Where(p => status == 0 || (int)p.Status == status)
            .Where(p => search.Length == 0
                || p.Number.Contains(search, StringComparison.OrdinalIgnoreCase)
                || p.PartyName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (p.InvoiceNumber?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();

        PlansGrid.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private InstallmentPlan? SelectedPlan => PlansGrid.SelectedItem as InstallmentPlan;
    private async void ContextOpen_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedPlan is not { } plan) return;
        var dialog = new InstallmentPlanWindow(plan.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void NewManual_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new InstallmentManualWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Details_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new InstallmentPlanWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new InstallmentRescheduleWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Related_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new RelatedRecordsWindow("installment", id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var plan = _all.FirstOrDefault(p => p.Id == id);
        if (plan is null || !UiMessage.Confirm($"طرح اقساط {plan.Number} حذف شود؟")) return;
        var result = await AppServices.Installments.DeletePlanAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف طرح اقساط انجام نشد.");
            return;
        }
        UiMessage.Info("طرح اقساط حذف شد.");
        await RefreshAsync();
    }

    private async void PayNext_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var plan = _all.FirstOrDefault(p => p.Id == id);
        var installment = plan?.Installments
            .Where(i => i.Status is not (InstallmentStatus.Paid or InstallmentStatus.Cancelled or InstallmentStatus.ChequePending))
            .OrderBy(i => i.Sequence).FirstOrDefault();
        if (installment is null)
        {
            UiMessage.Info("قسط قابل پرداختی در این طرح وجود ندارد.");
            await RefreshAsync();
            return;
        }
        var dialog = new InstallmentPaymentWindow(installment) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
}
