using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Small, opt-in motion helpers that are applied from styles so pages do not
/// need animation code. Every effect checks <see cref="ThemeManager.MotionEnabled"/>
/// at the moment it runs, therefore the "animations" setting and the Windows
/// reduced-motion preference are always respected.
/// </summary>
public static class HoverEffects
{
    private static readonly DependencyProperty StateProperty = DependencyProperty.RegisterAttached(
        "State", typeof(GlowState), typeof(HoverEffects), new PropertyMetadata(null));

    public static readonly DependencyProperty GlowProperty = DependencyProperty.RegisterAttached(
        "Glow", typeof(bool), typeof(HoverEffects), new PropertyMetadata(false, OnGlowChanged));

    public static readonly DependencyProperty TabFadeProperty = DependencyProperty.RegisterAttached(
        "TabFade", typeof(bool), typeof(HoverEffects), new PropertyMetadata(false, OnTabFadeChanged));

    public static bool GetGlow(DependencyObject element) => (bool)element.GetValue(GlowProperty);

    public static void SetGlow(DependencyObject element, bool value) =>
        element.SetValue(GlowProperty, value);

    public static bool GetTabFade(DependencyObject element) => (bool)element.GetValue(TabFadeProperty);

    public static void SetTabFade(DependencyObject element, bool value) =>
        element.SetValue(TabFadeProperty, value);

    private static void OnGlowChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;

        if ((bool)e.NewValue)
        {
            if (element.GetValue(StateProperty) is GlowState) return;
            var state = new GlowState(element);
            element.SetValue(StateProperty, state);
            element.MouseEnter += state.Enter;
            element.MouseLeave += state.Leave;
            element.Unloaded += state.Unloaded;
        }
        else if (element.GetValue(StateProperty) is GlowState state)
        {
            state.Detach();
            element.ClearValue(StateProperty);
        }
    }

    private static void OnTabFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TabControl tab) return;
        if ((bool)e.NewValue) tab.SelectionChanged += OnTabSelectionChanged;
        else tab.SelectionChanged -= OnTabSelectionChanged;
    }

    private static void OnTabSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not TabControl tab || !ThemeManager.MotionEnabled) return;

        // The content presenter re-binds to the new TabItem during the same
        // event, so animate after the next render pass.
        tab.Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() =>
        {
            if (tab.Template?.FindName("PART_SelectedContentHost", tab) is not ContentPresenter host)
                return;
            ThemeManager.FadeSlideIn(host, 6, 170);
        }));
    }

    private sealed class GlowState
    {
        private static readonly TimeSpan Duration = TimeSpan.FromMilliseconds(170);

        private readonly FrameworkElement _element;
        private DropShadowEffect? _effect;

        public GlowState(FrameworkElement element) => _element = element;

        public void Enter(object sender, MouseEventArgs e)
        {
            if (!ThemeManager.MotionEnabled) return;

            if (_effect is null)
            {
                // Never replace an effect that a style already applied.
                if (_element.Effect is not null) return;

                _effect = new DropShadowEffect
                {
                    Color = ResolveShadowColor(_element),
                    ShadowDepth = 4,
                    Direction = 270,
                    BlurRadius = 8,
                    Opacity = 0,
                    RenderingBias = RenderingBias.Performance
                };
                _element.Effect = _effect;
                _effect.BeginAnimation(DropShadowEffect.BlurRadiusProperty,
                    new DoubleAnimation(8, 20, Duration) { EasingFunction = CreateEase() });
            }
            else if (!ReferenceEquals(_element.Effect, _effect))
            {
                return;
            }

            // A quick re-enter can interrupt the fade-out; animating from the
            // current value keeps the glow continuous instead of flashing.
            _effect.BeginAnimation(DropShadowEffect.OpacityProperty,
                new DoubleAnimation(0.16, Duration) { EasingFunction = CreateEase() });
        }

        public void Leave(object sender, MouseEventArgs e)
        {
            if (_effect is null) return;

            var effect = _effect;
            var fade = new DoubleAnimation(0, Duration) { EasingFunction = CreateEase() };
            fade.Completed += (_, _) =>
            {
                if (_element.IsMouseOver) return;
                if (ReferenceEquals(_element.Effect, effect)) _element.ClearValue(UIElement.EffectProperty);
                if (ReferenceEquals(_effect, effect)) _effect = null;
            };
            effect.BeginAnimation(DropShadowEffect.OpacityProperty, fade);
        }

        public void Unloaded(object sender, RoutedEventArgs e) => Reset();

        public void Detach()
        {
            _element.MouseEnter -= Enter;
            _element.MouseLeave -= Leave;
            _element.Unloaded -= Unloaded;
            Reset();
        }

        private void Reset()
        {
            if (_effect is null) return;
            if (ReferenceEquals(_element.Effect, _effect))
                _element.ClearValue(UIElement.EffectProperty);
            _effect = null;
        }

        private static Color ResolveShadowColor(FrameworkElement element) =>
            element.TryFindResource("ShadowColor") is Color color ? color : Colors.Black;

        private static IEasingFunction CreateEase() =>
            new QuadraticEase { EasingMode = EasingMode.EaseOut };
    }
}
