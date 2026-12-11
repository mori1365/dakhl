using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class TreasuryAccountEditorWindow : Window
{
    private readonly bool _isBank;
    private readonly int _id;
    private BankAccount? _bank;
    private Cashbox? _cashbox;

    public TreasuryAccountEditorWindow(bool isBank, int id = 0)
    {
        InitializeComponent();
        _isBank = isBank;
        _id = id;
        BankFields.Visibility = isBank ? Visibility.Visible : Visibility.Collapsed;
        CashFields.Visibility = isBank ? Visibility.Collapsed : Visibility.Visible;
        TitleText.Text = isBank ? (id > 0 ? "ویرایش حساب بانکی" : "ثبت حساب بانکی") : (id > 0 ? "ویرایش صندوق" : "ثبت صندوق");
        SubtitleText.Text = isBank ? "اطلاعات حساب بانکی را تکمیل کنید" : "اطلاعات صندوق نقدی را تکمیل کنید";
        NameLabel.Text = isBank ? "نام حساب *" : "نام صندوق *";
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_id <= 0) return;
        try
        {
            if (_isBank)
            {
                _bank = (await AppServices.Treasury.GetBanksAsync()).FirstOrDefault(b => b.Id == _id);
                if (_bank is null) { UiMessage.Error("حساب بانکی یافت نشد."); Close(); return; }
                NameBox.Text = _bank.Name;
                BankNameBox.Text = _bank.BankName;
                AccountNumberBox.Text = _bank.AccountNumber;
                BranchBox.Text = _bank.Branch;
                IbanBox.Text = _bank.Iban;
                OpeningBalanceBox.Text = UiFormat.Money(_bank.OpeningBalance);
                ActiveCheckBox.IsChecked = _bank.IsActive;
                NotesBox.Text = _bank.Notes;
            }
            else
            {
                _cashbox = (await AppServices.Treasury.GetCashboxesAsync()).FirstOrDefault(c => c.Id == _id);
                if (_cashbox is null) { UiMessage.Error("صندوق یافت نشد."); Close(); return; }
                NameBox.Text = _cashbox.Name;
                ResponsibleBox.Text = _cashbox.Responsible;
                OpeningBalanceBox.Text = UiFormat.Money(_cashbox.OpeningBalance);
                ActiveCheckBox.IsChecked = _cashbox.IsActive;
                NotesBox.Text = _cashbox.Notes;
            }
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void PickBank_Click(object sender, RoutedEventArgs e)
    {
        var picker = new BankPickerWindow(BankCatalog.ResolveCode(BankNameBox.Text)) { Owner = this };
        if (picker.ShowDialog() != true || picker.SelectedBank is not { } bank) return;
        BankNameBox.Text = bank.Name;
        BankNameBox.CaretIndex = bank.Name.Length;
        RefreshBankMatch();
    }

    private void BankName_TextChanged(object sender, TextChangedEventArgs e) => RefreshBankMatch();

    private void RefreshBankMatch()
    {
        var info = BankCatalog.Find(BankCatalog.ResolveCode(BankNameBox.Text));
        var logo = BankLogoProvider.Get(info?.Code);
        if (info is null || logo is null)
        {
            BankMatchLogo.Source = null;
            BankMatchPanel.Visibility = Visibility.Collapsed;
            return;
        }

        BankMatchLogo.Source = logo;
        BankMatchText.Text = $"{info.Name} · شناسایی‌شده از فهرست بانک‌های ایران";
        BankMatchPanel.Visibility = Visibility.Visible;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            UiMessage.Error(_isBank ? "نام حساب را وارد کنید." : "نام صندوق را وارد کنید.");
            return;
        }
        if (_isBank && string.IsNullOrWhiteSpace(BankNameBox.Text))
        {
            UiMessage.Error("نام بانک را وارد کنید.");
            return;
        }
        var opening = UiFormat.ParseAmount(OpeningBalanceBox.Text);
        if (opening < 0)
        {
            UiMessage.Error("مانده اولیه نمی‌تواند منفی باشد.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            ServiceResult<int> result;
            if (_isBank)
            {
                var bank = _bank ?? new BankAccount();
                bank.Name = NameBox.Text.Trim();
                bank.BankName = BankNameBox.Text.Trim();
                bank.BankCode = BankCatalog.ResolveCode(bank.BankName);
                bank.AccountNumber = string.IsNullOrWhiteSpace(AccountNumberBox.Text) ? null : AccountNumberBox.Text.Trim();
                bank.Branch = string.IsNullOrWhiteSpace(BranchBox.Text) ? null : BranchBox.Text.Trim();
                bank.Iban = string.IsNullOrWhiteSpace(IbanBox.Text) ? null : IbanBox.Text.Trim();
                if (bank.Id == 0) bank.OpeningBalance = opening;
                bank.IsActive = ActiveCheckBox.IsChecked == true;
                bank.Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim();
                result = await AppServices.Treasury.SaveBankAsync(bank);
            }
            else
            {
                var cashbox = _cashbox ?? new Cashbox();
                cashbox.Name = NameBox.Text.Trim();
                cashbox.Responsible = string.IsNullOrWhiteSpace(ResponsibleBox.Text) ? null : ResponsibleBox.Text.Trim();
                if (cashbox.Id == 0) cashbox.OpeningBalance = opening;
                cashbox.IsActive = ActiveCheckBox.IsChecked == true;
                cashbox.Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : NotesBox.Text.Trim();
                result = await AppServices.Treasury.SaveCashboxAsync(cashbox);
            }

            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره حساب انجام نشد.");
                return;
            }
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره حساب با خطا مواجه شد:\n" + ex.Message);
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
