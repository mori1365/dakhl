using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class ChequeSettlementWindow : Window
{
    private readonly Cheque _cheque;

    public ChequeSettlementWindow(Cheque cheque)
    {
        InitializeComponent();
        _cheque = cheque;
        HeaderSubtitle.Text = FaText.Digits($"{cheque.DirectionName} · {cheque.StatusName}");
        NumberText.Text = FaText.Digits(cheque.Number);
        AmountText.Text = UiFormat.MoneyWithUnit(cheque.Amount);
        PartyText.Text = FaText.Digits(cheque.PartyName);
        BankText.Text = FaText.Digits(cheque.BankName);
        DueDateText.Text = UiFormat.Date(cheque.DueDate);
        DatePicker.SelectedDate = DateTime.Today;
        SettleAmountBox.Text = UiFormat.Money(cheque.RemainingAmount > 0 ? cheque.RemainingAmount : cheque.Amount);
        RemainingHintText.Text = $"مانده قابل وصول: {UiFormat.MoneyWithUnit(cheque.RemainingAmount > 0 ? cheque.RemainingAmount : cheque.Amount)}";
        WarningText.Text = cheque.Direction == ChequeDirection.Received
            ? "با تایید وصول، مبلغ چک به حساب بانکی انتخاب‌شده بستانکار و حساب چک‌های دریافتنی تسویه می‌شود."
            : "با تایید وصول، مبلغ چک از حساب بانکی انتخاب‌شده پرداخت و حساب چک‌های پرداختنی تسویه می‌شود.";
        if (cheque.DueDate.Date < DateTime.Today)
        {
            WarningPanel.Background = (System.Windows.Media.Brush)FindResource("WarningSoftBrush");
            WarningText.Text = "این چک از تاریخ سررسید گذشته است. " + WarningText.Text;
        }
        Loaded += async (_, _) => await LoadBanksAsync();
    }

    private async Task LoadBanksAsync()
    {
        try
        {
            var banks = await AppServices.Treasury.GetBanksAsync();
            var options = banks.Where(b => b.IsActive)
                .Select(b => TreasuryOption.ForBank(b))
                .ToList();
            BankAccountCombo.ItemsSource = options;
            if (_cheque.BankAccountId is int bankId)
            {
                var match = options.FirstOrDefault(o => o.Id == bankId);
                if (match is not null) BankAccountCombo.SelectedItem = match;
            }
            if (BankAccountCombo.SelectedItem is null && options.Count > 0) BankAccountCombo.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری حساب‌های بانکی با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (_cheque.Status != ChequeStatus.Pending)
        {
            UiMessage.Error("فقط چک در جریان قابل وصول است.");
            return;
        }
        if (BankAccountCombo.SelectedValue is not string key || !key.StartsWith("bank:"))
        {
            UiMessage.Error("حساب بانکی وصول را انتخاب کنید.");
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ وصول را انتخاب کنید.");
            return;
        }

        ConfirmButton.IsEnabled = false;
        try
        {
            var bankId = int.Parse(key[5..], CultureInfo.InvariantCulture);
            var amount = UiFormat.ParseAmount(SettleAmountBox.Text);
            var result = await AppServices.Cheques.ClearAsync(_cheque.Id, bankId, date, amount);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت وصول چک انجام نشد.");
                return;
            }
            UiMessage.Info("وصول چک با موفقیت ثبت شد.", "وصول چک");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت وصول چک با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            ConfirmButton.IsEnabled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
