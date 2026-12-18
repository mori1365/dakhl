using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class InstallmentRescheduleWindow : Window
{
    private readonly int _planId;
    private InstallmentPlan? _plan;

    public InstallmentRescheduleWindow(int planId)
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
            TitleText.Text = FaText.Digits("ویرایش زمان‌بندی " + _plan.Number);
            SubtitleText.Text = FaText.Digits($"{_plan.PartyName} · مبلغ تأمین‌شده {UiFormat.MoneyWithUnit(_plan.FinancedAmount)}");
            StartPicker.SelectedDate = _plan.StartDate;
            CountBox.Text = UiFormat.Number(_plan.InstallmentCount);
            InfoText.Text = "تعداد اقساط و تاریخ شروع دوباره محاسبه می‌شود. این امکان فقط برای طرح‌های فعال و بدون پرداخت یا چک است.";
            if (_plan.Status != InstallmentPlanStatus.Active ||
                _plan.Installments.Any(i => i.PaidAmount > 0.009m ||
                    i.Status is InstallmentStatus.Paid or InstallmentStatus.ChequePending))
            {
                SaveButton.IsEnabled = false;
                InfoText.Text = "این طرح پرداخت‌شده یا غیرفعال است و زمان‌بندی آن قابل تغییر نیست.";
            }
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری طرح اقساط با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_plan is null) return;
        if (StartPicker.SelectedDate is not DateTime start)
        {
            UiMessage.Error("تاریخ اولین قسط را انتخاب کنید.");
            return;
        }
        if (!int.TryParse(Dakhl.Domain.FaText.NormalizeDigits(CountBox.Text.Trim()), NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count is < 1 or > 120)
        {
            UiMessage.Error("تعداد اقساط باید بین ۱ تا ۱۲۰ باشد.");
            return;
        }
        if (!UiMessage.Confirm("زمان‌بندی اقساط این طرح دوباره ساخته شود؟")) return;
        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Installments.RescheduleAsync(_plan.Id, start, count);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ویرایش زمان‌بندی انجام نشد.");
                return;
            }
            UiMessage.Info("زمان‌بندی اقساط با موفقیت ویرایش شد.");
            DialogResult = true;
        }
        finally { SaveButton.IsEnabled = true; }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}