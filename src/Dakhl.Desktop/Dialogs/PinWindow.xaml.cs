using System.Windows;
using System.Windows.Input;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class PinWindow : Window
{
    private readonly string _storedPin;
    private int _attempts;

    public PinWindow(string storedPin)
    {
        InitializeComponent();
        _storedPin = storedPin;
        Loaded += (_, _) => PinInput.Focus();
    }

    private void Unlock_Click(object sender, RoutedEventArgs e) => TryUnlock();

    private void TryUnlock()
    {
        if (PinHasher.Verify(PinInput.Password, _storedPin))
        {
            DialogResult = true;
            return;
        }

        _attempts++;
        PinInput.Clear();
        PinInput.Focus();
        ErrorText.Visibility = Visibility.Visible;

        if (_attempts >= 5)
        {
            ErrorText.Text = "تعداد تلاش‌های ناموفق بیش از حد مجاز است. برنامه بسته می‌شود.";
            UnlockButton.IsEnabled = false;
            return;
        }

        ErrorText.Text = $"رمز عبور نادرست است. تلاش‌های باقی‌مانده: {5 - _attempts}";
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => System.Windows.Application.Current.Shutdown();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) System.Windows.Application.Current.Shutdown();
    }
}
