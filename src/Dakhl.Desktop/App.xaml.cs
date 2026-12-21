using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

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
        EventManager.RegisterClassHandler(typeof(TextBox), Keyboard.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(OnTextInputGotKeyboardFocus));
        EventManager.RegisterClassHandler(typeof(PasswordBox), Keyboard.GotKeyboardFocusEvent,
            new KeyboardFocusChangedEventHandler(OnTextInputGotKeyboardFocus));

        var culture = CultureInfo.GetCultureInfo("fa-IR");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(
            typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("fa-IR")));

        try
        {
            await AppServices.InitializeAsync();

            // Pull the encrypted backup from GitHub (when enabled) before the
            // theme, PIN and startup maintenance read the database, so those
            // settings reflect the freshly synced data set.
            await RunStartupSyncAsync();

            var settings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                settings = await AppServices.Maintenance.GetSettingsAsync();
                ThemeManager.Load(settings);
            }
            catch
            {
                // A missing settings table must not block startup; the light theme is the default.
            }

            // System housekeeping runs before user selection so recurring
            // invoices are generated with full system permissions.
            try
            {
                var due = await AppServices.Recurring.RunDueAsync();
                if (due.Value > 0) await AppServices.Audit.LogAsync("ایجاد", "recurring_invoice", null,
                    $"{due.Value} فاکتور تکرارشونده در زمان راه‌اندازی ثبت شد.");
            }
            catch
            {
                // see recurring invoice templates for the stored error
            }

            var activeUsers = await AppServices.Users.GetActiveAsync();
            if (activeUsers.Count == 0)
            {
                await AppServices.Users.EnsureDefaultAdminAsync();
                activeUsers = await AppServices.Users.GetActiveAsync();
            }

            AppUser? signedInUser;
            var requiresLogin = activeUsers.Count > 1 || activeUsers.Any(u => u.HasPin);
            if (requiresLogin)
            {
                var loginWindow = new LoginWindow(activeUsers,
                    settings.TryGetValue("company_name", out var loginCompany) ? loginCompany : null);
                if (loginWindow.ShowDialog() != true || loginWindow.AuthenticatedUser is null)
                {
                    Shutdown(0);
                    return;
                }
                signedInUser = loginWindow.AuthenticatedUser;
            }
            else
            {
                signedInUser = activeUsers[0];
            }
            AccessControl.SetUser(signedInUser);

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

    /// <summary>
    /// Keyboard tabbing into a text field selects its existing content so typing
    /// replaces it. Mouse clicks keep the caret where the user clicked.
    /// </summary>
    private static void OnTextInputGotKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (Mouse.LeftButton == MouseButtonState.Pressed) return;
        if (sender is TextBox textBox)
            textBox.SelectAll();
        else if (sender is PasswordBox passwordBox)
            passwordBox.SelectAll();
    }

    private static async Task RunStartupSyncAsync()
    {
        try
        {
            var sync = await AppServices.Sync.GetSettingsAsync();
            if (!sync.Enabled || !sync.AutoPullOnStartup || !sync.IsConfigured)
                return;

            var splash = new SyncSplashWindow();
            try
            {
                splash.Show();
                await Task.Delay(60);
                await AppServices.Sync.SyncOnStartupAsync();
            }
            finally
            {
                splash.Close();
            }
        }
        catch
        {
            // A sync failure must never block the application from starting;
            // the error is kept in the sync status shown in settings.
        }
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