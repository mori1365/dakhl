using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class AccountEditorWindow : Window
{
    private readonly int _id;
    private Account? _account;
    private List<Account> _all = new();

    public AccountEditorWindow(int id = 0)
    {
        InitializeComponent();
        _id = id;
        if (id > 0) TitleText.Text = "ویرایش حساب";
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _all = await AppServices.Accounts.GetAllAsync();
            if (_id > 0)
            {
                _account = _all.FirstOrDefault(a => a.Id == _id);
                if (_account is null) { UiMessage.Error("حساب یافت نشد."); Close(); return; }
                CodeBox.Text = FaText.Digits(_account.Code);
                NameBox.Text = FaText.Digits(_account.Name);
                SelectType(_account.Type);
                DescriptionBox.Text = FaText.Digits(_account.Description);
                PostableCheckBox.IsChecked = _account.IsPostable;
                ActiveCheckBox.IsChecked = _account.IsActive;
            }
            else
            {
                CodeBox.Text = FaText.Digits(SuggestCode());
            }

            var parents = _all.Where(a => a.Id != _id).OrderBy(a => a.Code)
                .Select(a => new AccountOption
                {
                    Id = a.Id,
                    Code = a.Code,
                    Name = a.Name,
                    Display = FaText.Digits($"{a.Code} — {a.Name}")
                })
                .ToList();
            ParentCombo.ItemsSource = parents;
            if (_account?.ParentId is int parentId)
                ParentCombo.SelectedValue = parentId;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات حساب با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private string SuggestCode()
    {
        var type = ReadType();
        var prefix = ((int)type).ToString();
        var max = _all.Where(a => a.Code.StartsWith(prefix) && a.Code.Length == 4)
            .Select(a => int.TryParse(a.Code, out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return max == 0 ? prefix + "001" : (max + 1).ToString(CultureInfo.InvariantCulture);
    }

    private AccountType ReadType() =>
        TypeCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value)
            ? (AccountType)value : AccountType.Asset;

    private void SelectType(AccountType type)
    {
        foreach (var item in TypeCombo.Items.OfType<ComboBoxItem>())
            if (item.Tag is string tag && int.TryParse(tag, out var value) && value == (int)type)
            {
                item.IsSelected = true;
                return;
            }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CodeBox.Text))
        {
            UiMessage.Error("کد حساب را وارد کنید.");
            return;
        }
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            UiMessage.Error("نام حساب را وارد کنید.");
            return;
        }
        var account = _account ?? new Account();
        account.Code = FaText.NormalizeDigits(CodeBox.Text).Trim();
        account.Name = FaText.NormalizeDigits(NameBox.Text).Trim();
        account.Type = ReadType();
        account.ParentId = ParentCombo.SelectedValue is int parent && parent > 0 ? parent : null;
        account.IsPostable = PostableCheckBox.IsChecked == true;
        account.IsActive = ActiveCheckBox.IsChecked == true;
        account.Description = string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : FaText.NormalizeDigits(DescriptionBox.Text).Trim();

        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Accounts.SaveAsync(account);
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
