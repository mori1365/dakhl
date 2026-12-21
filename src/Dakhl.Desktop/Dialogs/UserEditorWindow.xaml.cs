using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class UserEditorWindow : Window
{
    private readonly AppUser? _existing;

    public UserEditorWindow(AppUser? existing)
    {
        InitializeComponent();
        _existing = existing;
        if (existing is not null)
        {
            HeaderTitle.Text = "ویرایش کاربر";
            DisplayNameBox.Text = FaText.Digits(existing.DisplayName);
            UsernameBox.Text = existing.Username;
            SelectRole(existing.Role);
            ActiveCheck.IsChecked = existing.IsActive;
            PinHint.Text = existing.HasPin
                ? "برای حفظ رمز فعلی، کادرها را خالی بگذارید؛ برای تغییر رمز، رمز جدید را وارد کنید."
                : "این کاربر رمز عبور ندارد؛ در صورت تمایل رمز جدید تعیین کنید.";
            PinLabel.Text = "رمز عبور جدید (اختیاری)";
        }
        else
        {
            SelectRole(UserRole.Seller);
        }
        UpdateRoleDescription();
    }

    private void SelectRole(UserRole role)
    {
        foreach (var item in RoleCombo.Items.OfType<ComboBoxItem>())
            if (item.Tag is string tag && int.TryParse(tag, out var value) && value == (int)role)
            {
                item.IsSelected = true;
                return;
            }
    }

    private UserRole SelectedRole =>
        RoleCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value)
            ? (UserRole)value : UserRole.Viewer;

    private void RoleCombo_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateRoleDescription();

    private void UpdateRoleDescription()
    {
        if (RoleDescriptionText is not null)
            RoleDescriptionText.Text = RolePermissions.Description(SelectedRole);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageUsers)) return;
        if (string.IsNullOrWhiteSpace(DisplayNameBox.Text))
        {
            UiMessage.Error("نام نمایشی کاربر را وارد کنید.");
            return;
        }
        if (string.IsNullOrWhiteSpace(UsernameBox.Text))
        {
            UiMessage.Error("نام کاربری را وارد کنید.");
            return;
        }
        var pin = NewPinBox.Password?.Trim() ?? "";
        var confirm = ConfirmPinBox.Password?.Trim() ?? "";
        if (pin.Length > 0 && pin.Length < 4)
        {
            UiMessage.Error("رمز عبور باید حداقل ۴ کاراکتر باشد.");
            return;
        }
        if (pin.Length > 0 && !string.Equals(pin, confirm, StringComparison.Ordinal))
        {
            UiMessage.Error("رمز عبور و تکرار آن یکسان نیست.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var user = new AppUser
            {
                Id = _existing?.Id ?? 0,
                DisplayName = FaText.NormalizeDigits(DisplayNameBox.Text).Trim(),
                Username = FaText.NormalizeDigits(UsernameBox.Text).Trim(),
                Role = SelectedRole,
                IsActive = ActiveCheck.IsChecked == true
            };
            var result = await AppServices.Users.SaveAsync(user, pin.Length > 0 ? pin : null);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره کاربر ناموفق بود.");
                return;
            }
            await AppServices.Audit.LogAsync(_existing is null ? "ایجاد" : "ویرایش", "user", result.Value,
                $"کاربر «{user.DisplayName}» ({user.Username}) با نقش {RolePermissions.DisplayName(user.Role)} ذخیره شد.");
            UiMessage.Info("اطلاعات کاربر ذخیره شد.");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره کاربر با خطا مواجه شد:\n" + ex.Message);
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
