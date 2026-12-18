using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class InstallmentPlanWindow : Window
{
    private readonly int _planId;
    private InstallmentPlan? _plan;

    public InstallmentPlanWindow(int planId)
    {
        InitializeComponent();
        _planId = planId;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _plan = await AppServices.Installments.GetPlanAsync(_planId);
            if (_plan is null)
            {
                UiMessage.Error("طرح اقساط یافت نشد.");
                Close();
                return;
            }

            TitleText.Text = FaText.Digits("طرح اقساط " + _plan.Number);
            SubtitleText.Text = FaText.Digits($"فاکتور {_plan.InvoiceNumber} · {_plan.DirectionName} · {UiFormat.DateLong(_plan.StartDate)}");
            StatusText.Text = _plan.StatusName;
            var statusBg = _plan.Status == InstallmentPlanStatus.Completed ? "SuccessSoftBrush"
                : _plan.Status == InstallmentPlanStatus.Cancelled ? "DangerSoftBrush" : "PrimarySoftBrush";
            var statusFg = _plan.Status == InstallmentPlanStatus.Completed ? "SuccessBrush"
                : _plan.Status == InstallmentPlanStatus.Cancelled ? "DangerBrush" : "PrimaryDarkBrush";
            StatusBadge.Background = (System.Windows.Media.Brush)FindResource(statusBg);
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource(statusFg);

            TotalText.Text = UiFormat.MoneyWithUnit(_plan.TotalAmount);
            DownPaymentText.Text = UiFormat.MoneyWithUnit(_plan.DownPayment);
            PaidText.Text = UiFormat.MoneyWithUnit(_plan.PaidAmount);
            RemainingText.Text = UiFormat.MoneyWithUnit(_plan.Remaining);
            InvoiceText.Text = _plan.InvoiceNumber is null ? "—" : FaText.Digits(_plan.InvoiceNumber);
            PartyText.Text = FaText.Digits(_plan.PartyName);
            CountText.Text = UiFormat.Number(_plan.InstallmentCount) + " قسط";
            StartText.Text = UiFormat.Date(_plan.StartDate);
            PlanProgress.Value = (double)_plan.Progress;
            ProgressText.Text = UiFormat.Percent(_plan.Progress);
            InstallmentsGrid.ItemsSource = _plan.Installments;
            CancelPlanButton.Visibility = _plan.Status == InstallmentPlanStatus.Active
                ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری طرح اقساط با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Pay_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: Installment installment }) return;
        var dialog = new InstallmentPaymentWindow(installment) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadAsync();
    }

    private async void CancelPlan_Click(object sender, RoutedEventArgs e)
    {
        if (_plan is null) return;
        if (!UiMessage.Confirm($"طرح اقساط {_plan.Number} لغو شود؟")) return;
        var result = await AppServices.Installments.CancelPlanAsync(_plan.Id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "لغو طرح انجام نشد.");
            return;
        }
        UiMessage.Info("طرح اقساط لغو شد.");
        await LoadAsync();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
