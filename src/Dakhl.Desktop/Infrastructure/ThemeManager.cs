using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Dakhl.Desktop.Infrastructure;

public enum AppTheme
{
    Light,
    Dark
}

public enum MenuLayoutKind
{
    Vertical,
    Horizontal
}

/// <summary>
/// Swaps the palette resource dictionary at runtime. Every visual uses
/// DynamicResource for palette brushes, so open windows update immediately
/// without being recreated.
/// </summary>
public static class ThemeManager
{
    private const string ThemeSetting = "theme";
    private const string AnimationsSetting = "animations";
    private const string MenuLayoutSetting = "menu_layout";
    private const string HomeBackgroundSetting = "home_background";

    public static AppTheme Current { get; private set; } = AppTheme.Light;

    public static bool AnimationsEnabled { get; private set; } = true;

    /// <summary>Which shell menu the main window renders; persisted with the appearance settings.</summary>
    public static MenuLayoutKind MenuLayout { get; private set; } = MenuLayoutKind.Vertical;

    /// <summary>File name (inside the app data backgrounds folder) for the welcome page image.</summary>
    public static string? HomeBackground { get; private set; }

    public static event Action? ThemeChanged;

    public static event Action? MenuLayoutChanged;

    public static event Action? HomeBackgroundChanged;

    /// <summary>Animations are skipped when the user or Windows asks for reduced motion.</summary>
    public static bool MotionEnabled => AnimationsEnabled && SystemParameters.ClientAreaAnimation;

    public static void Load(IReadOnlyDictionary<string, string> settings)
    {
        var theme = settings.TryGetValue(ThemeSetting, out var value) &&
                    string.Equals(value, "dark", StringComparison.OrdinalIgnoreCase)
            ? AppTheme.Dark
            : AppTheme.Light;

        AnimationsEnabled = !settings.TryGetValue(AnimationsSetting, out var animations) ||
                            !string.Equals(animations, "false", StringComparison.OrdinalIgnoreCase);

        MenuLayout = settings.TryGetValue(MenuLayoutSetting, out var layout) &&
                     string.Equals(layout, "horizontal", StringComparison.OrdinalIgnoreCase)
            ? MenuLayoutKind.Horizontal
            : MenuLayoutKind.Vertical;

        HomeBackground = settings.TryGetValue(HomeBackgroundSetting, out var background) &&
                         !string.IsNullOrWhiteSpace(background)
            ? background.Trim()
            : null;

        Apply(theme);
    }

    public static void Apply(AppTheme theme, bool notify = true)
    {
        var app = System.Windows.Application.Current;
        if (app is null) return;

        var palette = new ResourceDictionary
        {
            Source = new Uri(
                $"pack://application:,,,/Dakhl.Desktop;component/Themes/Palette.{theme}.xaml",
                UriKind.Absolute)
        };

        var dictionaries = app.Resources.MergedDictionaries;
        var index = -1;
        for (var i = 0; i < dictionaries.Count; i++)
        {
            var source = dictionaries[i].Source?.OriginalString ?? string.Empty;
            if (source.Contains("Palette.Light.xaml", StringComparison.OrdinalIgnoreCase) ||
                source.Contains("Palette.Dark.xaml", StringComparison.OrdinalIgnoreCase))
            {
                index = i;
                break;
            }
        }

        if (index >= 0) dictionaries[index] = palette;
        else dictionaries.Insert(0, palette);

        Current = theme;
        if (notify) ThemeChanged?.Invoke();
    }

    public static void SetAnimations(bool enabled) => AnimationsEnabled = enabled;

    public static void SetMenuLayout(MenuLayoutKind layout)
    {
        if (MenuLayout == layout) return;
        MenuLayout = layout;
        MenuLayoutChanged?.Invoke();
    }

    public static void SetHomeBackground(string? fileName)
    {
        var normalized = string.IsNullOrWhiteSpace(fileName) ? null : fileName.Trim();
        if (string.Equals(HomeBackground, normalized, StringComparison.Ordinal)) return;
        HomeBackground = normalized;
        HomeBackgroundChanged?.Invoke();
    }

    public static Dictionary<string, string> ToSettings() => new(StringComparer.OrdinalIgnoreCase)
    {
        [ThemeSetting] = Current == AppTheme.Dark ? "dark" : "light",
        [AnimationsSetting] = AnimationsEnabled ? "true" : "false",
        [MenuLayoutSetting] = MenuLayout == MenuLayoutKind.Horizontal ? "horizontal" : "vertical",
        [HomeBackgroundSetting] = HomeBackground ?? ""
    };

    /// <summary>Runs a short fade/slide that is safe for windows and pages.</summary>
    public static void FadeSlideIn(FrameworkElement element, double fromY = 10, int durationMs = 220)
    {
        if (!MotionEnabled) return;

        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        var transform = element.RenderTransform as TranslateTransform;
        if (transform is null)
        {
            transform = new TranslateTransform(0, fromY);
            element.RenderTransform = transform;
        }
        else
        {
            transform.Y = fromY;
        }

        element.Opacity = 1;
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            });
        transform.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(fromY, 0, TimeSpan.FromMilliseconds(durationMs + 60))
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.Stop
            });
    }

    public static void FadeIn(FrameworkElement element, int durationMs = 160)
    {
        if (!MotionEnabled) return;
        element.Opacity = 1;
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(durationMs))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
                FillBehavior = FillBehavior.Stop
            });
    }

    /// <summary>Waits for the dispatcher to finish a render pass before animating.</summary>
    public static void OnRendered(FrameworkElement element, Action action) =>
        element.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, action);
}
