using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Small Win32 touches that make borderless windows feel native:
/// rounded corners and an immersive dark frame on Windows 11.
/// </summary>
public static class WindowEffects
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmWindowCornerRound = 2;

    private static readonly DependencyProperty MotionAppliedProperty =
        DependencyProperty.RegisterAttached(
            "MotionApplied", typeof(bool), typeof(WindowEffects), new PropertyMetadata(false));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    public static void ApplyChrome(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        var round = DwmWindowCornerRound;
        _ = DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref round, sizeof(int));

        var dark = ThemeManager.Current == AppTheme.Dark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref dark, sizeof(int));
    }

    public static void AnimateIn(Window window)
    {
        if (window is MainWindow) return;
        if ((bool)window.GetValue(MotionAppliedProperty)) return;
        window.SetValue(MotionAppliedProperty, true);

        if (!ThemeManager.MotionEnabled) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var transform = new TranslateTransform(0, 0);
        window.RenderTransform = transform;
        window.Opacity = 1;

        window.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            });
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(240))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            });
    }
}
