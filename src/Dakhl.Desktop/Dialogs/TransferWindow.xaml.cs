using System.Windows;
using System.Windows.Input;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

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
                .Select(c => TreasuryOption.ForCashbox(c))
                .Concat(banks.Where(b => b.IsActive)
                    .Select(b => TreasuryOption.ForBank(b)))
                .ToList();
            FromCombo.ItemsSource = options;
            ToCombo.ItemsSource = options;
            if (options.Count > 0) FromCombo.SelectedIndex = 0;
            if (options.Count > 1) ToCombo.SelectedIndex = 1;
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø¨Ø§Ø±Ú¯Ø°Ø§Ø±ÛŒ Ø­Ø³Ø§Ø¨â€ŒÙ‡Ø§ Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (FromCombo.SelectedValue is not string fromKey || ToCombo.SelectedValue is not string toKey)
        {
            UiMessage.Error("Ø­Ø³Ø§Ø¨ Ù…Ø¨Ø¯Ø£ Ùˆ Ù…Ù‚ØµØ¯ Ø±Ø§ Ø§Ù†ØªØ®Ø§Ø¨ Ú©Ù†ÛŒØ¯.");
            return;
        }
        if (fromKey == toKey)
        {
            UiMessage.Error("Ø­Ø³Ø§Ø¨ Ù…Ø¨Ø¯Ø£ Ùˆ Ù…Ù‚ØµØ¯ Ù†Ø¨Ø§ÛŒØ¯ ÛŒÚ©ÛŒ Ø¨Ø§Ø´Ù†Ø¯.");
            return;
        }
        var amount = UiFormat.ParseAmount(AmountBox.Text);
        if (amount <= 0)
        {
            UiMessage.Error("Ù…Ø¨Ù„Øº Ø§Ù†ØªÙ‚Ø§Ù„ Ø¨Ø§ÛŒØ¯ Ø¨Ø²Ø±Ú¯â€ŒØªØ± Ø§Ø² ØµÙØ± Ø¨Ø§Ø´Ø¯.");
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("ØªØ§Ø±ÛŒØ® Ø§Ù†ØªÙ‚Ø§Ù„ Ø±Ø§ Ø§Ù†ØªØ®Ø§Ø¨ Ú©Ù†ÛŒØ¯.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var (fromCashbox, fromBank) = ParseAccount(fromKey);
            var (toCashbox, toBank) = ParseAccount(toKey);
            var result = await AppServices.Treasury.CreateTransferAsync(fromCashbox, fromBank, toCashbox, toBank,
                amount, date, string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : FaText.NormalizeDigits(DescriptionBox.Text).Trim());
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "Ø«Ø¨Øª Ø§Ù†ØªÙ‚Ø§Ù„ Ø§Ù†Ø¬Ø§Ù… Ù†Ø´Ø¯.");
                return;
            }
            UiMessage.Info("Ø§Ù†ØªÙ‚Ø§Ù„ ÙˆØ¬Ù‡ Ø¨Ø§ Ù…ÙˆÙÙ‚ÛŒØª Ø«Ø¨Øª Ø´Ø¯.", "Ø§Ù†ØªÙ‚Ø§Ù„ ÙˆØ¬Ù‡");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø«Ø¨Øª Ø§Ù†ØªÙ‚Ø§Ù„ Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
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
