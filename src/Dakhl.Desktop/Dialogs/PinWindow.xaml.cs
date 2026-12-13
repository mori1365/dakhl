using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class PinWindow : Window
{
    private const int MaxAttempts = 5;

    private readonly string _storedPin;
    private int _attempts;
    private bool _unlocked;

    public PinWindow(string storedPin, string? companyName = null)
    {
        InitializeComponent();
        _storedPin = storedPin;

        if (!string.IsNullOrWhiteSpace(companyName))
            SubtitleText.Text = $"برای ورود به «{companyName.Trim()}»، رمز عبور برنامه را وارد کنید";

        VersionText.Text = "v" + (Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

        Loaded += (_, _) =>
        {
            PlayEntrance();
            PinInput.Focus();
        };
    }

    private void Unlock_Click(object sender, RoutedEventArgs e) => TryUnlock();

    private void TryUnlock()
    {
        if (_unlocked) return;

        if (PinHasher.Verify(PinInput.Password, _storedPin))
        {
            _unlocked = true;
            DialogResult = true;
            return;
        }

        _attempts++;
        PinInput.Clear();
        PinInput.Focus();
        Shake();

        if (_attempts >= MaxAttempts)
        {
            ShowError("تعداد تلاش‌های ناموفق بیش از حد مجاز است. برنامه بسته می‌شود.");
            UnlockButton.IsEnabled = false;
            return;
        }

        ShowError($"رمز عبور نادرست است. تلاش‌های باقی‌مانده: {MaxAttempts - _attempts}");
    }

    private void ShowError(string message)
    {
        ErrorText.Text = message;
        HintText.Visibility = Visibility.Collapsed;
        ErrorPanel.Visibility = Visibility.Visible;
        ErrorPanel.BeginAnimation(OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
    }

    private void PinInput_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (ErrorPanel.Visibility != Visibility.Visible || PinInput.Password.Length == 0) return;

        ErrorPanel.BeginAnimation(OpacityProperty, null);
        ErrorPanel.Opacity = 1;
        ErrorPanel.Visibility = Visibility.Collapsed;
        HintText.Visibility = Visibility.Visible;
    }

    private void PlayEntrance()
    {
        var transform = new TranslateTransform(0, 16);
        CardBorder.RenderTransform = transform;
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(16, 0, TimeSpan.FromMilliseconds(280))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            });

        BeginAnimation(OpacityProperty, new DoubleAnimation(0.35, 1, TimeSpan.FromMilliseconds(220)));
    }

    private void Shake()
    {
        if (CardBorder.RenderTransform is not TranslateTransform transform)
        {
            transform = new TranslateTransform();
            CardBorder.RenderTransform = transform;
        }

        var animation = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(420)
        };
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(-10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(70))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(9, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(-7, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(210))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280))));
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(360))));
        transform.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    private void Card_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        try
        {
            if (e.ButtonState == MouseButtonState.Pressed) DragMove();
        }
        catch
        {
            // Dragging is a convenience; never let it interrupt unlocking.
        }
    }

    private void Exit_Click(object sender, RoutedEventArgs e) => System.Windows.Application.Current.Shutdown();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) System.Windows.Application.Current.Shutdown();
    }
}
