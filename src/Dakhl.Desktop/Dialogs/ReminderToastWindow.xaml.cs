using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

/// <summary>
/// Small always-on-top toast shown outside the main window so overdue cheques
/// and installments are noticed even when Dakhl is minimized. It closes itself
/// after a few seconds and never steals keyboard focus.
/// </summary>
public partial class ReminderToastWindow : Window
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(12) };
    private readonly Action _openAction;

    public ReminderToastWindow(ReminderSummary summary, Action openAction)
    {
        InitializeComponent();
        _openAction = openAction;
        HeadlineText.Text = Dakhl.Domain.FaText.Digits(summary.Headline);
        AmountText.Text = "Ø¬Ù…Ø¹ Ù…Ø¨Ù„Øº " + UiFormat.Money(summary.TotalAmount) + " Ø±ÛŒØ§Ù„";
        if (summary.OverdueCount > 0)
        {
            HeadlineText.Foreground = (System.Windows.Media.Brush)FindResource("DangerBrush");
        }

        Loaded += OnLoaded;
        Closed += (_, _) => _timer.Stop();
        _timer.Tick += (_, _) => Dismiss();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 18;
        Top = area.Bottom - ActualHeight - 18;
        ApplyAnimations();

        if (ThemeManager.MotionEnabled)
        {
            var fade = new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220));
            BeginAnimation(OpacityProperty, fade);
        }
        else
        {
            Opacity = 1;
        }

        _timer.Start();
    }

    private void ApplyAnimations()
    {
        // Respect the global "animations" setting; no motion is used when disabled.
        if (!ThemeManager.MotionEnabled) Opacity = 1;
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is System.Windows.Controls.Button) return;
        Open();
    }

    private void Open_Click(object sender, RoutedEventArgs e) => Open();

    private void Open()
    {
        _timer.Stop();
        Close();
        _openAction();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Dismiss();

    private void Dismiss()
    {
        _timer.Stop();
        if (!ThemeManager.MotionEnabled)
        {
            Close();
            return;
        }

        var fade = new System.Windows.Media.Animation.DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(160));
        fade.Completed += (_, _) => Close();
        BeginAnimation(OpacityProperty, fade);
    }
}
