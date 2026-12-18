using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Dakhl.Desktop;

/// <summary>
/// Small borderless notice shown while the startup pull talks to GitHub.
/// It is built in code so it can be displayed before the main window and
/// before the theme manager has applied the user's palette.
/// </summary>
internal sealed class SyncSplashWindow : Window
{
    public SyncSplashWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        FlowDirection = FlowDirection.RightToLeft;
        FontFamily = (System.Windows.Application.Current?.TryFindResource("AppFont") as FontFamily)
                     ?? new FontFamily("Vazirmatn, Segoe UI");

        var surface = System.Windows.Application.Current?.TryFindResource("SurfaceBrush") as Brush ?? Brushes.White;
        var text = System.Windows.Application.Current?.TryFindResource("TextBrush") as Brush ?? Brushes.Black;
        var muted = System.Windows.Application.Current?.TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;
        var primary = System.Windows.Application.Current?.TryFindResource("PrimaryBrush") as Brush ?? Brushes.DodgerBlue;
        var border = System.Windows.Application.Current?.TryFindResource("BorderBrush") as Brush ?? Brushes.LightGray;

        Content = new Border
        {
            Width = 400,
            Padding = new Thickness(30, 28, 30, 24),
            Background = surface,
            BorderBrush = border,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(16),
            Effect = new DropShadowEffect
            {
                BlurRadius = 28,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.18
            },
            Child = BuildContent(text, muted, primary)
        };
    }

    private static UIElement BuildContent(Brush text, Brush muted, Brush primary)
    {
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = "دَخل",
            FontSize = 28,
            FontWeight = FontWeights.Bold,
            Foreground = primary,
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, 0, 0, 14)
        });
        stack.Children.Add(new TextBlock
        {
            Text = "در حال دریافت اطلاعات همگام‌سازی",
            FontSize = 15,
            FontWeight = FontWeights.SemiBold,
            Foreground = text,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap
        });
        stack.Children.Add(new TextBlock
        {
            Text = "در حال بررسی نسخه جدید روی گیت‌هاب...",
            FontSize = 12,
            Foreground = muted,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        });
        stack.Children.Add(new ProgressBar
        {
            IsIndeterminate = true,
            Height = 4,
            Margin = new Thickness(0, 18, 0, 0),
            Foreground = primary,
            BorderThickness = new Thickness(0)
        });
        return stack;
    }
}
