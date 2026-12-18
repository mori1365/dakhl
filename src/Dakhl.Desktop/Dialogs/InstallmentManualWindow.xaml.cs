using System.Windows;
using System.Windows.Input;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class InstallmentManualWindow : Window
{
    public InstallmentManualWindow()
    {
        InitializeComponent();
        StartDatePicker.SelectedDate = DateTime.Today;
    }

    private async void Window_Loaded(object sender, RoutedEventArgs e)
    {
        try
        {
            var parties = await AppServices.Parties.GetAllAsync();
            PartyCombo.ItemsSource = parties
                .Where(p => p.IsActive && p.Type != PartyType.Employee && p.Type != PartyType.Shareholder)
                .Select(p => new PartyOption { Id = p.Id, Name = p.Name, Display = FaText.Digits($"{p.Name} - {p.TypeName}") })
                .ToList();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری طرف حساب‌ها ناموفق بود:\n" + ex.Message);
        }
        Recalc();
        TotalAmountBox.TextChanged += (_, _) => Recalc();
        DownPaymentBox.TextChanged += (_, _) => Recalc();
        CountBox.TextChanged += (_, _) => Recalc();
    }

    private void Recalc()
    {
        if (PerInstallmentText is null) return;
        var total = UiFormat.ParseAmount(TotalAmountBox.Text);
        var down = UiFormat.ParseAmount(DownPaymentBox.Text);
        var count = (int)UiFormat.ParseAmount(CountBox.Text);
        if (count <= 0) count = 1;
        var financed = Math.Max(0, total - down);
        var each = count > 0 ? Math.Round(financed / count, 0) : 0;
        PerInstallmentText.Text = UiFormat.MoneyWithUnit(each);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (PartyCombo.SelectedValue is not int partyId || partyId <= 0)
        {
            UiMessage.Error("طرف حساب را انتخاب کنید.");
            return;
        }
        var total = UiFormat.ParseAmount(TotalAmountBox.Text);
        var down = UiFormat.ParseAmount(DownPaymentBox.Text);
        var count = (int)UiFormat.ParseAmount(CountBox.Text);
        var start = StartDatePicker.SelectedDate ?? DateTime.Today;
        var direction = DirectionCombo.SelectedIndex == 1 ? ChequeDirection.Issued : ChequeDirection.Received;
        var description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : FaText.NormalizeDigits(DescriptionBox.Text).Trim();

        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Installments.CreateManualAsync(partyId, direction, total, down, count, start, description);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت برنامه اقساط ناموفق بود.");
                return;
            }
            UiMessage.Info("برنامه اقساط با موفقیت ثبت شد.", "ثبت اقساط");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت برنامه اقساط با خطا مواجه شد:\n" + ex.Message);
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
    private void Window_KeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
