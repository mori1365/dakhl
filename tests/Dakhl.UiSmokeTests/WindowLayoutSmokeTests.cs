using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Dakhl.Desktop.Dialogs;
using Xunit;
using WpfApp = System.Windows.Application;

namespace Dakhl.UiSmokeTests;

/// <summary>
/// Small smoke harness for WPF windows: ensures key windows can be created and
/// laid out at a realistic minimum size without throwing. This catches the class
/// of regressions where RTL text/controls overlap or overflow.
/// </summary>
public sealed class WindowLayoutSmokeTests
{
    [Fact]
    public void PinWindow_Renders_Within_Default_Bounds()
    {
        Sta.Run(() =>
        {
            EnsureAppResources();

            var window = new PinWindow("pbkdf2-sha256====", "ورود تست");
            try
            {
                Layout(window, 960, 640);

                var card = Assert.IsType<Border>(window.FindName("CardBorder"));
                Assert.True(card.ActualWidth > 0, "Card should have width.");
                Assert.True(card.ActualWidth <= 960, $"Card overflowed window width: {card.ActualWidth}");

                // No visible FrameworkElement inside the card should extend outside it.
                AssertNoHorizontalOverflow(card, 960);
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void TextPromptWindow_Renders_Within_Default_Bounds()
    {
        Sta.Run(() =>
        {
            EnsureAppResources();
            var window = new TextPromptWindow("عنوان", "متن پیام", "تایید", false);
            try
            {
                Layout(window, 520, 320);
                var content = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
                Assert.True(content.ActualWidth > 0);
                Assert.True(content.ActualWidth <= 520);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void InstallmentManualWindow_Renders_Within_Default_Bounds()
    {
        Sta.Run(() =>
        {
            EnsureAppResources();
            var window = new InstallmentManualWindow();
            try
            {
                // Do not Show() this window: its Loaded handler calls AppServices
                // (not initialized in the smoke-test host) and would open a modal
                // error MessageBox, hanging the test run. Measure its content directly.
                window.Width = 560;
                window.Height = 620;
                var content = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
                content.Measure(new Size(560, 620));
                content.Arrange(new Rect(0, 0, 560, 620));
                content.UpdateLayout();
                Assert.True(content.ActualWidth > 0);
                Assert.True(content.ActualWidth <= 560);
            }
            finally { window.Close(); }
        });
    }

    private static void Layout(Window window, double width, double height)
    {
        // WPF windows cannot be narrower than the OS minimum-tracking width.
        // Use a width that is safely above that limit so the smoke test measures
        // our layout rather than the OS clamping the window.
        window.Width = width;
        window.Height = height;
        window.Show();
        PumpLayout(window);
    }

    private static void PumpLayout(Window window)
    {
        window.UpdateLayout();
        window.Dispatcher.Invoke(() => { }, DispatcherPriority.Render);
        window.UpdateLayout();
    }

    private static void AssertNoHorizontalOverflow(FrameworkElement root, double hostWidth)
    {
        foreach (var element in Descendants(root).OfType<FrameworkElement>())
        {
            if (!element.IsVisible || element.ActualWidth <= 0 || element.ActualHeight <= 0)
                continue;

            // Ignore elements that participate in their own scroll viewport.
            if (element is ScrollViewer) continue;

            GeneralTransform transform;
            try
            {
                transform = element.TransformToAncestor(root);
            }
            catch
            {
                continue;
            }

            var topLeft = transform.Transform(new Point(0, 0));
            var topRight = transform.Transform(new Point(element.ActualWidth, 0));
            const double tolerance = 2;
            Assert.True(topLeft.X >= -tolerance, $"{element.GetType().Name} overflowed left: {topLeft.X:F1}");
            Assert.True(topRight.X <= hostWidth + tolerance,
                $"{element.GetType().Name} overflowed right: {topRight.X:F1} > {hostWidth:F1}");
        }
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var nested in Descendants(child))
                yield return nested;
        }
    }

    private static void EnsureAppResources()
    {
        if (WpfApp.Current is null)
            new WpfApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        var app = WpfApp.Current!;
        Merge(app, "Themes/Palette.Light.xaml");
        Merge(app, "Themes/Theme.xaml");
        Merge(app, "Themes/Converters.xaml");
    }

    private static void Merge(WpfApp app, string path)
    {
        var assemblyName = typeof(Dakhl.Desktop.App).Assembly.GetName().Name;
        var uri = new Uri($"pack://application:,,,/{assemblyName};component/{path}", UriKind.Absolute);
        if (app.Resources.MergedDictionaries.Any(d => d.Source == uri))
            return;

        app.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = uri });
    }
}

internal static class Sta
{
    public static void Run(Action action)
    {
        Exception? captured = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                dispatcher.Invoke(action);
                dispatcher.InvokeShutdown();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (captured is not null)
            throw new TargetInvocationException(captured);
    }
}
