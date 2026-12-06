using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Dakhl.Desktop.Controls;

public partial class KpiCard : UserControl
{
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty CaptionProperty =
        DependencyProperty.Register(nameof(Caption), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty IconProperty =
        DependencyProperty.Register(nameof(Icon), typeof(string), typeof(KpiCard), new PropertyMetadata(""));
    public static readonly DependencyProperty AccentProperty =
        DependencyProperty.Register(nameof(Accent), typeof(Brush), typeof(KpiCard),
            new PropertyMetadata(new SolidColorBrush(Color.FromRgb(14, 159, 110))));
    public static readonly DependencyProperty AccentSoftProperty =
        DependencyProperty.Register(nameof(AccentSoft), typeof(Brush), typeof(KpiCard),
            new PropertyMetadata(new SolidColorBrush(Color.FromRgb(231, 248, 241))));

    public KpiCard() => InitializeComponent();

    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Value { get => (string)GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public string Caption { get => (string)GetValue(CaptionProperty); set => SetValue(CaptionProperty, value); }
    public string Icon { get => (string)GetValue(IconProperty); set => SetValue(IconProperty, value); }
    public Brush Accent { get => (Brush)GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public Brush AccentSoft { get => (Brush)GetValue(AccentSoftProperty); set => SetValue(AccentSoftProperty, value); }
}
