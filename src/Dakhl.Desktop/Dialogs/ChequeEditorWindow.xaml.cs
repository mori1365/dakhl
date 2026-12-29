using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class ChequeEditorWindow : Window
{
    private readonly int _chequeId;

    public ChequeEditorWindow()
    {
        InitializeComponent();
        var today = DateTime.Today;
        IssueDatePicker.SelectedDate = today;
        DueDatePicker.SelectedDate = today.AddMonths(1);
        Loaded += async (_, _) => await LoadAsync();
    }

    public ChequeEditorWindow(int chequeId) : this()
    {
        _chequeId = chequeId;
        HeaderTitle.Text = "ویرایش چک";
        HeaderSubtitle.Text = "اطلاعات چک در جریان را اصلاح کنید";
        SaveLabel.Text = "ذخیره تغییرات";
    }

    private async Task LoadAsync()
    {
        try
        {
            var parties = await AppServices.Parties.GetAllAsync();
            PartyCombo.ItemsSource = parties.Where(p => p.IsActive && p.Type != PartyType.Employee && p.Type != PartyType.Shareholder)
                .Select(p => new PartyOption { Id = p.Id, Name = p.Name, Display = FaText.Digits($"{p.Name} — {p.TypeName}") }).ToList();

            var banks = await AppServices.Treasury.GetBanksAsync();
            BankAccountCombo.ItemsSource = banks.Where(b => b.IsActive)
                .Select(b => TreasuryOption.ForBank(b)).ToList();

            if (_chequeId > 0)
            {
                var cheque = (await AppServices.Cheques.GetAllAsync()).FirstOrDefault(x => x.Id == _chequeId);
                if (cheque is null)
                {
                    UiMessage.Error("چک مورد نظر یافت نشد.");
                    Close();
                    return;
                }
                DirectionCombo.SelectedIndex = cheque.Direction == ChequeDirection.Received ? 0 : 1;
                NumberBox.Text = FaText.Digits(cheque.Number);
                SerialBox.Text = FaText.Digits(cheque.Serial ?? "");
                SayadIdBox.Text = FaText.Digits(cheque.SayadId ?? "");
                PartyCombo.SelectedValue = cheque.PartyId;
                BankNameBox.Text = FaText.Digits(cheque.BankName);
                AccountNumberBox.Text = FaText.Digits(cheque.AccountNumber ?? "");
                AmountBox.Text = UiFormat.Money(cheque.Amount);
                IssueDatePicker.SelectedDate = cheque.IssueDate;
                DueDatePicker.SelectedDate = cheque.DueDate;
                BankAccountCombo.SelectedValue = cheque.BankAccountId is int bankId ? "bank:" + bankId : null;
                DescriptionBox.Text = FaText.Digits(cheque.Description ?? "");
                GuaranteeCheck.IsChecked = cheque.IsGuarantee;
            }
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NumberBox.Text))
        {
            UiMessage.Error("شماره چک را وارد کنید.");
            return;
        }
        if (PartyCombo.SelectedValue is not int partyId || partyId <= 0)
        {
            UiMessage.Error("طرف حساب چک را انتخاب کنید.");
            return;
        }
        if (string.IsNullOrWhiteSpace(BankNameBox.Text))
        {
            UiMessage.Error("نام بانک را وارد کنید.");
            return;
        }
        var amount = UiFormat.ParseAmount(AmountBox.Text);
        if (amount <= 0)
        {
            UiMessage.Error("مبلغ چک باید بزرگ‌تر از صفر باشد.");
            return;
        }
        if (DueDatePicker.SelectedDate is not DateTime due)
        {
            UiMessage.Error("تاریخ سررسید را انتخاب کنید.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var cheque = new Cheque
            {
                Id = _chequeId,
                Number = FaText.NormalizeDigits(NumberBox.Text).Trim(),
                Serial = string.IsNullOrWhiteSpace(SerialBox.Text) ? null : FaText.NormalizeDigits(SerialBox.Text).Trim(),
                SayadId = string.IsNullOrWhiteSpace(SayadIdBox.Text) ? null : FaText.NormalizeDigits(SayadIdBox.Text).Trim(),
                Direction = ReadDirection(),
                Status = ChequeStatus.Pending,
                PartyId = partyId,
                BankName = FaText.NormalizeDigits(BankNameBox.Text).Trim(),
                AccountNumber = string.IsNullOrWhiteSpace(AccountNumberBox.Text) ? null : FaText.NormalizeDigits(AccountNumberBox.Text).Trim(),
                Amount = amount,
                IssueDate = IssueDatePicker.SelectedDate ?? DateTime.Today,
                DueDate = due,
                BankAccountId = BankAccountCombo.SelectedValue is string key && key.StartsWith("bank:")
                    ? int.Parse(key[5..], CultureInfo.InvariantCulture) : null,
                Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : FaText.NormalizeDigits(DescriptionBox.Text).Trim(),
                IsGuarantee = GuaranteeCheck.IsChecked == true
            };
            var result = _chequeId > 0
                ? await AppServices.Cheques.UpdateManualAsync(cheque)
                : await AppServices.Cheques.SaveManualAsync(cheque);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? (_chequeId > 0 ? "ویرایش چک انجام نشد." : "ثبت چک انجام نشد."));
                return;
            }
            UiMessage.Info(_chequeId > 0 ? "تغییرات چک ذخیره شد." : "چک با موفقیت ثبت شد.",
                _chequeId > 0 ? "ویرایش چک" : "ثبت چک");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت چک با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private ChequeDirection ReadDirection() =>
        DirectionCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value)
            ? (ChequeDirection)value : ChequeDirection.Received;

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
