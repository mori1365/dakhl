using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class InstallmentPaymentWindow : Window
{
    private readonly Installment _installment;

    public InstallmentPaymentWindow(Installment installment)
    {
        InitializeComponent();
        _installment = installment;
        SequenceText.Text = UiFormat.Number(installment.Sequence);
        AmountText.Text = UiFormat.MoneyWithUnit(installment.Remaining);
        DueDateText.Text = UiFormat.Date(installment.DueDate);
        SubtitleText.Text = $"طرح {installment.PlanNumber} · {installment.PartyName}";
        DatePicker.SelectedDate = DateTime.Today;
        InfoText.Text = "با تایید پرداخت، قسط تسویه و سند حسابداری مربوطه در دفتر روزنامه ثبت می‌شود.";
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
            AccountCombo.ItemsSource = options;
            if (options.Count > 0) AccountCombo.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری حساب‌ها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private PaymentMethod ReadMethod() =>
        MethodCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value)
            ? (PaymentMethod)value : PaymentMethod.Cash;

    private void Method_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        var isCheque = ReadMethod() == PaymentMethod.Cheque;
        AccountPanel.Visibility = isCheque ? Visibility.Collapsed : Visibility.Visible;
        ChequePanel.Visibility = isCheque ? Visibility.Visible : Visibility.Collapsed;
        InfoText.Text = isCheque
            ? "با ثبت چک، قسط در وضعیت در انتظار چک قرار می‌گیرد و پس از وصول در دفتر چک تسویه می‌شود."
            : "با تایید پرداخت، قسط تسویه و سند حسابداری مربوطه در دفتر روزنامه ثبت می‌شود.";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ پرداخت را انتخاب کنید.");
            return;
        }
        var method = ReadMethod();
        int? cashboxId = null;
        int? bankId = null;
        if (method == PaymentMethod.Cheque)
        {
            if (string.IsNullOrWhiteSpace(ChequeNumberBox.Text) || string.IsNullOrWhiteSpace(ChequeBankBox.Text))
            {
                UiMessage.Error("شماره چک و نام بانک را وارد کنید.");
                return;
            }
        }
        else
        {
            if (AccountCombo.SelectedValue is not string key)
            {
                UiMessage.Error("صندوق یا حساب بانکی را انتخاب کنید.");
                return;
            }
            var parts = key.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[1], out var id))
            {
                UiMessage.Error("حساب انتخاب‌شده معتبر نیست.");
                return;
            }
            if (parts[0] == "cashbox") cashboxId = id; else bankId = id;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Installments.PayAsync(_installment.Id, method, cashboxId, bankId, date,
                method == PaymentMethod.Cheque ? ChequeNumberBox.Text.Trim() : null,
                method == PaymentMethod.Cheque ? ChequeBankBox.Text.Trim() : null,
                method == PaymentMethod.Cheque && !string.IsNullOrWhiteSpace(ChequeSerialBox.Text)
                    ? ChequeSerialBox.Text.Trim() : null);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت پرداخت قسط انجام نشد.");
                return;
            }
            UiMessage.Info("پرداخت قسط با موفقیت ثبت شد.", "پرداخت قسط");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت پرداخت قسط با خطا مواجه شد:\n" + ex.Message);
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
