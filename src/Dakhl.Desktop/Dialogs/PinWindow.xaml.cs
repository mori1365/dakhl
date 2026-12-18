using System.Reflection;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;
using PinHasher = Dakhl.Infrastructure.Security.PinHasher;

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
            SubtitleText.Text = Dakhl.Domain.FaText.Digits($"Ø¨Ø±Ø§ÛŒ ÙˆØ±ÙˆØ¯ Ø¨Ù‡ Â«{companyName.Trim()}Â»ØŒ Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø±Ø§ ÙˆØ§Ø±Ø¯ Ú©Ù†ÛŒØ¯");

        VersionText.Text = "v" + Dakhl.Domain.FaText.Digits(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");

        ApplyBackground();

        Loaded += (_, _) =>
        {
            PlayEntrance();
            PinInput.Focus();
        };
    }

    /// <summary>
    /// Uses the same background as the welcome page: a user-selected image when
    /// one is configured, otherwise the bundled Iranian architecture photo.
    /// The scrim keeps the login card readable on top of a bright photo.
    /// </summary>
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
            ShowError("ØªØ¹Ø¯Ø§Ø¯ ØªÙ„Ø§Ø´â€ŒÙ‡Ø§ÛŒ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÛŒØ´ Ø§Ø² Ø­Ø¯ Ù…Ø¬Ø§Ø² Ø§Ø³Øª. Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø¨Ø³ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.");
            UnlockButton.IsEnabled = false;
            return;
        }

        ShowError($"Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ù†Ø§Ø¯Ø±Ø³Øª Ø§Ø³Øª. ØªÙ„Ø§Ø´â€ŒÙ‡Ø§ÛŒ Ø¨Ø§Ù‚ÛŒâ€ŒÙ…Ø§Ù†Ø¯Ù‡: {MaxAttempts - _attempts}");
    }

    private void ShowError(string message)
    {
        ErrorText.Text = Dakhl.Domain.FaText.Digits(message);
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
