using System.Windows;
using System.Windows.Input;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class TransferWindow : Window
{
    public TransferWindow()
    {
        InitializeComponent();
        DatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var cashboxes = await AppServices.Treasury.GetCashboxesAsync();
            var banks = await AppServices.Treasury.GetBanksAsync();
            var options = cashboxes.Where(c => c.IsActive)
                .Select(c => new TreasuryOption { Key = "cashbox:" + c.Id, Kind = "cashbox", Id = c.Id, Display = $"صندوق — {c.Name}" })
                .Concat(banks.Where(b => b.IsActive)
                    .Select(b => new TreasuryOption { Key = "bank:" + b.Id, Kind = "bank", Id = b.Id, Display = $"بانک — {b.Name} ({b.BankName})" }))
                .ToList();
            FromCombo.ItemsSource = options;
            ToCombo.ItemsSource = options;
            if (options.Count > 0) FromCombo.SelectedIndex = 0;
            if (options.Count > 1) ToCombo.SelectedIndex = 1;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری حساب‌ها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (FromCombo.SelectedValue is not string fromKey || ToCombo.SelectedValue is not string toKey)
        {
            UiMessage.Error("حساب مبدأ و مقصد را انتخاب کنید.");
            return;
        }
        if (fromKey == toKey)
        {
            UiMessage.Error("حساب مبدأ و مقصد نباید یکی باشند.");
            return;
        }
        var amount = UiFormat.ParseAmount(AmountBox.Text);
        if (amount <= 0)
        {
            UiMessage.Error("مبلغ انتقال باید بزرگ‌تر از صفر باشد.");
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ انتقال را انتخاب کنید.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var (fromCashbox, fromBank) = ParseAccount(fromKey);
            var (toCashbox, toBank) = ParseAccount(toKey);
            var result = await AppServices.Treasury.CreateTransferAsync(fromCashbox, fromBank, toCashbox, toBank,
                amount, date, string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : DescriptionBox.Text.Trim());
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت انتقال انجام نشد.");
                return;
            }
            UiMessage.Info("انتقال وجه با موفقیت ثبت شد.", "انتقال وجه");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت انتقال با خطا مواجه شد:\n" + ex.Message);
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
