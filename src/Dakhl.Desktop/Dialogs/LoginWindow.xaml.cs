using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class LoginWindow : Window
{
    private readonly List<AppUser> _users;
    private readonly bool _allowAppExit;

    public AppUser? AuthenticatedUser { get; private set; }

    public LoginWindow(IEnumerable<AppUser> users, string? companyName = null, bool allowAppExit = true)
    {
        InitializeComponent();
        _users = users.ToList();
        _allowAppExit = allowAppExit;
        ExitButton.Content = allowAppExit ? "خروج از برنامه" : "بستن";
        UserCombo.ItemsSource = _users;
        if (_users.Count > 0) UserCombo.SelectedIndex = 0;

        if (!string.IsNullOrWhiteSpace(companyName))
            SubtitleText.Text = FaText.Digits($"ورود به «{companyName.Trim()}» — کاربر و رمز عبور خود را وارد کنید");
        VersionText.Text = "v" + FaText.Digits(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
        ApplyBackground();
        Loaded += (_, _) =>
        {
            if (UserCombo.SelectedItem is AppUser { HasPin: true }) PinInput.Focus();
            else UserCombo.Focus();
        };
    }

    private void ApplyBackground()
    {
        var image = HomeBackgroundStore.Load(ThemeManager.HomeBackground, 1920)
                    ?? HomeBackgroundStore.LoadDefault(1920);
        if (image is null) return;
        PhotoLayer.Background = new ImageBrush(image)
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center
        };
        PhotoLayer.Opacity = 1;
        ScrimLayer.Opacity = 1;
    }

    private void UserCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ErrorPanel is not null) ErrorPanel.Visibility = Visibility.Collapsed;
        if (UserCombo.SelectedItem is not AppUser user) return;
        PinInput.Clear();
        PinInput.IsEnabled = user.HasPin;
        HintText.Text = user.HasPin
            ? "رمز عبور این کاربر را وارد کنید."
            : "این کاربر رمز عبور ندارد؛ برای ورود دکمه ورود را بزنید.";
        if (user.HasPin) PinInput.Focus();
    }

    private void PinInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ErrorPanel.Visibility == Visibility.Visible)
            ErrorPanel.Visibility = Visibility.Collapsed;
    }

    private async void Login_Click(object sender, RoutedEventArgs e) => await TryLoginAsync();

    private async Task TryLoginAsync()
    {
        if (LoginButton is null || !LoginButton.IsEnabled) return;
        if (UserCombo.SelectedItem is not AppUser user)
        {
            ShowError("یک کاربر را انتخاب کنید.");
            return;
        }

        LoginButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Users.AuthenticateAsync(user.Id, PinInput.Password);
            if (!result.Success || result.Value is null)
            {
                ShowError(result.Error ?? "ورود ناموفق بود.");
                PinInput.Clear();
                PinInput.Focus();
                return;
            }
            AuthenticatedUser = result.Value;
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ShowError("ورود با خطا مواجه شد: " + ex.Message);
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private void ShowError(string message)
    {
        ErrorText.Text = FaText.Digits(message);
        ErrorPanel.Visibility = Visibility.Visible;
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Exit_Click(object sender, RoutedEventArgs e)
    {
        if (_allowAppExit) System.Windows.Application.Current.Shutdown();
        else Close();
    }
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        if (_allowAppExit) System.Windows.Application.Current.Shutdown();
        else Close();
    }
}
