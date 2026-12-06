using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop;

public partial class App : System.Windows.Application
{
    /// <summary>Result of the automatic backup / integrity pass performed at startup.</summary>
    public static BackupMaintenanceResult? StartupMaintenance { get; private set; }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler(OnWindowLoaded));

        var culture = CultureInfo.GetCultureInfo("fa-IR");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("fa-IR")));

        try
        {
            await AppServices.InitializeAsync();

            try
            {
                ThemeManager.Load(await AppServices.Maintenance.GetSettingsAsync());
            }
            catch
            {
                // A missing settings table must not block startup; the light theme is the default.
            }

            try
            {
                StartupMaintenance = await AppServices.Maintenance.RunStartupMaintenanceAsync();
            }
            catch (Exception ex)
            {
                StartupMaintenance = new BackupMaintenanceResult
                {
                    IntegrityOk = false,
                    IntegrityMessage = ex.Message,
                    Error = ex.Message
                };
            }

            var window = new MainWindow();
            MainWindow = window;
            window.Show();
            ShutdownMode = ShutdownMode.OnMainWindowClose;
        }
        catch (Exception ex)
        {
            try
            {
                System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dakhl-startup-error.txt"),
                    DateTime.Now.ToString("O") + Environment.NewLine + ex);
            }
            catch
            {
                // startup diagnostics must never mask the original error
            }
            MessageBox.Show("راه‌اندازی برنامه با خطا مواجه شد:\n" + ex.Message,
                "دخل — خطای راه‌اندازی", MessageBoxButton.OK, MessageBoxImage.Error,
                MessageBoxResult.OK, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            Shutdown(1);
        }
    }

    private static void OnWindowLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is Window window)
            WindowEffects.AnimateIn(window);
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        try
        {
            System.IO.File.WriteAllText(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dakhl-startup-error.txt"),
                DateTime.Now.ToString("O") + Environment.NewLine + e.Exception);
        }
        catch
        {
            // ignore logging failures
        }

        UiMessage.Error("خطای پیش‌بینی‌نشده در برنامه رخ داد:\n" + e.Exception.Message,
            "دخل — خطای برنامه");

        e.Handled = true;
        ShutdownMode = ShutdownMode.OnMainWindowClose;
    }
}