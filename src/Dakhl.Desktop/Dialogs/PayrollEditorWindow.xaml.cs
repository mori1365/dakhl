using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class PayrollEditorWindow : Window
{
    public PayrollEditorWindow()
    {
        InitializeComponent();
        PayDatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var parties = await AppServices.Parties.GetAllAsync();
            PartyCombo.ItemsSource = parties
                .Where(p => p.IsActive)
                .OrderBy(p => p.Type == PartyType.Employee ? 0 : 1)
                .ThenBy(p => p.Name)
                .Select(p => new PartyOption { Id = p.Id, Name = p.Name, Display = FaText.Digits($"{p.Name} — {p.TypeName}") })
                .ToList();
            UpdateTotals();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void Amount_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdateTotals();

    private void UpdateTotals()
    {
        if (GrossText is null || NetText is null) return;
        var gross = UiFormat.ParseAmount(BaseBox.Text) + UiFormat.ParseAmount(AllowanceBox.Text) +
                    UiFormat.ParseAmount(OvertimeBox.Text);
        var deductions = UiFormat.ParseAmount(DeductionBox.Text) + UiFormat.ParseAmount(InsuranceBox.Text) +
                         UiFormat.ParseAmount(TaxBox.Text);
        var net = gross - deductions;
        GrossText.Text = "جمع حقوق: " + UiFormat.MoneyWithUnit(gross);
        NetText.Text = "خالص پرداختی: " + UiFormat.MoneyWithUnit(net);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PartyCombo.SelectedValue is not int partyId || partyId <= 0)
        {
            UiMessage.Error("کارمند را انتخاب کنید.");
            return;
        }
        if (PayDatePicker.SelectedDate is not DateTime payDate)
        {
            UiMessage.Error("تاریخ پرداخت را انتخاب کنید.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var entry = new PayrollEntry
            {
                PartyId = partyId,
                PayDate = payDate,
                BaseSalary = UiFormat.ParseAmount(BaseBox.Text),
                Allowances = UiFormat.ParseAmount(AllowanceBox.Text),
                Overtime = UiFormat.ParseAmount(OvertimeBox.Text),
                Insurance = UiFormat.ParseAmount(InsuranceBox.Text),
                Tax = UiFormat.ParseAmount(TaxBox.Text),
                Deductions = UiFormat.ParseAmount(DeductionBox.Text),
                LeaveDays = UiFormat.ParseAmount(LeaveBox.Text),
                Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim()
            };

            var result = await AppServices.Payroll.SaveAsync(entry);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت حقوق انجام نشد.");
                return;
            }
            await AppServices.Audit.LogAsync("ایجاد", "payroll", result.Value,
                $"فیش حقوق «{entry.PartyName}» به مبلغ خالص {UiFormat.Money(entry.Net)} ثبت شد.");
            UiMessage.Info("فیش حقوق ثبت و سند حسابداری آن صادر شد.", "حقوق و دستمزد");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت حقوق با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
