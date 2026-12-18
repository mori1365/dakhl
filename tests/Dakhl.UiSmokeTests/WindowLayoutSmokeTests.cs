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

            var window = new PinWindow("pbkdf2-sha256$100000$c2FsdA==$aGFzaA==", "شرکت نمونه");
            try
            {
                Layout(window, 960, 640);

                var card = Assert.IsType<Border>(window.FindName("CardBorder"));
                Assert.True(card.ActualWidth > 0, "Card should have width.");
                Assert.True(card.ActualWidth <= 960, $"Card overflowed window width: {card.ActualWidth}");

                // No visible FrameworkElement inside the card should extend outside the card bounds.
                AssertNoHorizontalOverflow(card, card.ActualWidth);
            }
            finally
            {
                window.Close();
            }
        });
    }

    private static void Layout(Window window, double width, double height)
    {
        // Measure/arrange the content without showing a real desktop window.
        window.SizeToContent = SizeToContent.Manual;
        window.Width = width;
        window.Height = height;
        window.ApplyTemplate();

        var content = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
    }

    private static void AssertNoHorizontalOverflow(FrameworkElement root, double maxWidth)
    {
        foreach (var element in Descendants(root).OfType<FrameworkElement>())
        {
            if (element.Visibility != Visibility.Visible) continue;
            if (element.ActualWidth <= 0 || element.ActualHeight <= 0) continue;
            if (IsClippedByAncestor(element, root)) continue;

            // Decorative shapes may intentionally extend past bounds while clipped by design.
            if (element is System.Windows.Shapes.Shape) continue;

            // Translate the element bounds to the root's coordinate space.
            GeneralTransform transform;
            try
            {
                transform = element.TransformToAncestor(root);
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            var bounds = transform.TransformBounds(new Rect(0, 0, element.ActualWidth, element.ActualHeight));
            Assert.True(bounds.Left >= -1, $"{element.GetType().Name} '{element.Name}' overflowed left: {bounds.Left:F1}");
            Assert.True(bounds.Right <= maxWidth + 1, $"{element.GetType().Name} '{element.Name}' overflowed right: {bounds.Right:F1} > {maxWidth}");
        }
    }

    private static bool IsClippedByAncestor(DependencyObject element, DependencyObject root)
    {
        var current = element;
        while (current is not null && current != root)
        {
            if (current is UIElement ui)
            {
                if (ui.Clip is not null) return true;
                if (ui is FrameworkElement fe && fe.ClipToBounds) return true;
            }

            current = VisualTreeHelper.GetParent(current);
        }

        return false;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        var count = VisualTreeHelper.GetChildrenCount(root);
        for (var i = 0; i < count; i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child))
                yield return descendant;
        }
    }

    private static void EnsureAppResources()
    {
        if (WpfApp.Current is null)
        {
            _ = new WpfApp { ShutdownMode = ShutdownMode.OnExplicitShutdown };
        }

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
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                action();
            }
            catch (Exception ex)
            {
                error = ex;
            }
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });

        thread.SetApartmentState(ApartmentState.STA);
        thread.IsBackground = true;
        thread.Start();
        thread.Join();

        if (error is not null)
            throw new TargetInvocationException(error);
    }
}
