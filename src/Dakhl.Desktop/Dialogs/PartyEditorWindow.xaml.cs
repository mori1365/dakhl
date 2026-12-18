using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class PartyEditorWindow : Window
{
    private readonly int _partyId;
    private Party? _party;

    public PartyEditorWindow(int partyId = 0)
    {
        InitializeComponent();
        _partyId = partyId;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        if (_partyId > 0)
        {
            _party = await AppServices.Parties.GetByIdAsync(_partyId);
            if (_party is null)
            {
                UiMessage.Error("شخص مورد نظر یافت نشد.");
                Close();
                return;
            }

            HeaderTitle.Text = "ویرایش اطلاعات شخص";
            HeaderSubtitle.Text = FaText.Digits($"ویرایش «{_party.Name}» — کد {_party.Code}");
            CodeBox.Text = FaText.Digits(_party.Code);
            NameBox.Text = FaText.Digits(_party.Name);
            SelectType(_party.Type);
            NationalIdBox.Text = FaText.Digits(_party.NationalId ?? "");
            EconomicCodeBox.Text = FaText.Digits(_party.EconomicCode ?? "");
            PhoneBox.Text = FaText.Digits(_party.Phone ?? "");
            MobileBox.Text = FaText.Digits(_party.Mobile ?? "");
            EmailBox.Text = FaText.Digits(_party.Email ?? "");
            PostalCodeBox.Text = FaText.Digits(_party.PostalCode ?? "");
            AddressBox.Text = FaText.Digits(_party.Address ?? "");
            NotesBox.Text = FaText.Digits(_party.Notes ?? "");
            CreditLimitBox.Text = UiFormat.Money(_party.CreditLimit);
            ActiveCheck.IsChecked = _party.IsActive;
            BalancePanel.Visibility = Visibility.Visible;
            var balance = _party.Receivable - _party.Payable;
            BalanceText.Text = UiFormat.MoneyWithUnit(balance);
            BalanceText.Foreground = balance > 0
                ? (System.Windows.Media.Brush)FindResource("SuccessBrush")
                : (System.Windows.Media.Brush)FindResource("DangerBrush");
        }
        else
        {
            CodeBox.Text = FaText.Digits(await NextCodeAsync());
        }

        NameBox.Focus();
    }

    private async Task<string> NextCodeAsync()
    {
        var all = await AppServices.Parties.GetAllAsync(null, true);
        var max = 0;
        foreach (var p in all)
        {
            var digits = new string(p.Code.Where(char.IsDigit).ToArray());
            if (int.TryParse(digits, out var n) && n > max) max = n;
        }
        return "P-" + (max + 1).ToString("0000");
    }

    private void SelectType(PartyType type)
    {
        foreach (var item in TypeCombo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && int.TryParse(tag, out var value) && value == (int)type)
            {
                item.IsSelected = true;
                return;
            }
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            UiMessage.Error("نام شخص را وارد کنید.");
            NameBox.Focus();
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var party = _party ?? new Party();
            party.Code = FaText.NormalizeDigits(CodeBox.Text).Trim();
            party.Name = FaText.NormalizeDigits(NameBox.Text).Trim();
            party.Type = TypeCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var type)
                ? (PartyType)type : PartyType.Customer;
            party.NationalId = string.IsNullOrWhiteSpace(NationalIdBox.Text) ? null : FaText.NormalizeDigits(NationalIdBox.Text).Trim();
            party.EconomicCode = string.IsNullOrWhiteSpace(EconomicCodeBox.Text) ? null : FaText.NormalizeDigits(EconomicCodeBox.Text).Trim();
            party.Phone = string.IsNullOrWhiteSpace(PhoneBox.Text) ? null : FaText.NormalizeDigits(PhoneBox.Text).Trim();
            party.Mobile = string.IsNullOrWhiteSpace(MobileBox.Text) ? null : FaText.NormalizeDigits(MobileBox.Text).Trim();
            party.Email = string.IsNullOrWhiteSpace(EmailBox.Text) ? null : FaText.NormalizeDigits(EmailBox.Text).Trim();
            party.PostalCode = string.IsNullOrWhiteSpace(PostalCodeBox.Text) ? null : FaText.NormalizeDigits(PostalCodeBox.Text).Trim();
            party.Address = string.IsNullOrWhiteSpace(AddressBox.Text) ? null : FaText.NormalizeDigits(AddressBox.Text).Trim();
            party.Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : FaText.NormalizeDigits(NotesBox.Text).Trim();
            party.CreditLimit = Math.Max(0, UiFormat.ParseAmount(CreditLimitBox.Text));
            party.IsActive = ActiveCheck.IsChecked == true;

            var result = await AppServices.Parties.SaveAsync(party);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره اطلاعات انجام نشد.");
                return;
            }

            await AppServices.Audit.LogAsync(_party is null ? "ایجاد" : "ویرایش", "party", party.Id,
                $"شخص «{party.Name}» ذخیره شد.");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره اطلاعات با خطا مواجه شد:\n" + ex.Message);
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

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }
}
