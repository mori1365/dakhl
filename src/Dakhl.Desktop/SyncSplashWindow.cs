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

        var surface = System.Windows.Application.Current?.TryFindResource("SurfaceBrush") as Brush ?? Brushes.White;
        var text = System.Windows.Application.Current?.TryFindResource("TextBrush") as Brush ?? Brushes.Black;
        var muted = System.Windows.Application.Current?.TryFindResource("MutedBrush") as Brush ?? Brushes.Gray;
        var primary = System.Windows.Application.Current?.TryFindResource("PrimaryBrush") as Brush ?? Brushes.SteelBlue;

        var panel = new Border
        {
            Background = surface,
            CornerRadius = new CornerRadius(16),
            Padding = new Thickness(36, 26, 36, 26),
            Effect = new DropShadowEffect
            {
                BlurRadius = 22,
                ShadowDepth = 4,
                Opacity = 0.22,
                Color = Colors.Black
            }
        };

        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        stack.Children.Add(new TextBlock
        {
            Text = "Ø¯Ø®Ù„",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Foreground = primary,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Ø¯Ø± Ø­Ø§Ù„ Ø¨Ø±Ø±Ø³ÛŒ Ù‡Ù…Ú¯Ø§Ù…â€ŒØ³Ø§Ø²ÛŒ Ø¨Ø§ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨â€¦",
            FontSize = 12,
            Foreground = text,
            Margin = new Thickness(0, 12, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = "Ø¯Ø± ØµÙˆØ±Øª ÙˆØ¬ÙˆØ¯ Ù†Ø³Ø®Ù‡ Ø¬Ø¯ÛŒØ¯ØŒ Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ Ø¨Ù‡â€ŒØµÙˆØ±Øª Ø®ÙˆØ¯Ú©Ø§Ø± Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ù…ÛŒâ€ŒØ´ÙˆÙ†Ø¯.",
            FontSize = 9.5,
            Foreground = muted,
            Margin = new Thickness(0, 6, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Center
        });
        panel.Child = stack;
        Content = panel;
    }
}
