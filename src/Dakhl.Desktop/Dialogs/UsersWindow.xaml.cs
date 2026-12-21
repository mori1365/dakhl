using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class UsersWindow : Window
{
    private List<AppUser> _all = new();

    public UsersWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _all = await AppServices.Users.GetAllAsync();
            UsersGrid.ItemsSource = _all;
            SummaryText.Text = $"{UiFormat.Number(_all.Count)} کاربر | فعال: {UiFormat.Number(_all.Count(x => x.IsActive))} | نقش شما: {AccessControl.CurrentUser?.RoleName ?? "—"}";
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری کاربران ناموفق بود:\n" + ex.Message);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageUsers)) return;
        var dialog = new UserEditorWindow(null) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageUsers)) return;
        var user = sender is FrameworkElement { Tag: AppUser tagged }
            ? tagged
            : UsersGrid.SelectedItem as AppUser;
        if (user is null) return;
        var dialog = new UserEditorWindow(user) { Owner = this };
        if (dialog.ShowDialog() == true) await LoadAsync();
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageUsers)) return;
        if (sender is not FrameworkElement { Tag: AppUser user }) return;
        if (user.Id == AccessControl.CurrentUser?.Id)
        {
            UiMessage.Error("نمی‌توانید حساب کاربری خودتان را غیرفعال کنید.");
            return;
        }
        var result = await AppServices.Users.SetActiveAsync(user.Id, !user.IsActive);
        if (!result.Success) { UiMessage.Error(result.Error ?? "تغییر وضعیت ناموفق بود."); return; }
        await LoadAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageUsers)) return;
        if (sender is not FrameworkElement { Tag: AppUser user }) return;
        if (user.Id == AccessControl.CurrentUser?.Id)
        {
            UiMessage.Error("نمی‌توانید حساب کاربری خودتان را حذف کنید.");
            return;
        }
        if (!UiMessage.Confirm($"کاربر «{user.DisplayName}» حذف شود؟")) return;
        var result = await AppServices.Users.DeleteAsync(user.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف کاربر ناموفق بود."); return; }
        await LoadAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
