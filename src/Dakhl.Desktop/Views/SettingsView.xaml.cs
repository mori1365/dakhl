using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Microsoft.Win32;

namespace Dakhl.Desktop.Views;

public partial class SettingsView : UserControl, IRefreshablePage
{
    private bool _appearanceLoading;

    public SettingsView()
    {
        InitializeComponent();
        DatabasePathText.Text = AppServices.DatabasePath;
        VersionText.Text = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
        Loaded += async (_, _) => await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            CompanyNameBox.Text = Get(settings, "company_name");
            CompanyPhoneBox.Text = Get(settings, "company_phone");
            CompanyEconomicCodeBox.Text = Get(settings, "company_economic_code");
            CompanyAddressBox.Text = Get(settings, "company_address");
            InvoiceFooterBox.Text = Get(settings, "invoice_footer");
            if (System.Windows.Application.Current.MainWindow is MainWindow main)
                main.ApplyBusinessIdentity(CompanyNameBox.Text);

            AutoBackupCheck.IsChecked = !string.Equals(Get(settings, "auto_backup_enabled"), "false",
                StringComparison.OrdinalIgnoreCase);
            var retention = Get(settings, "backup_retention");
            RetentionBox.Text = string.IsNullOrWhiteSpace(retention) ? "30" : retention;
            BackupFolderText.Text = AppServices.Maintenance.BackupFolderPath;

            _appearanceLoading = true;
            LightThemeOption.IsChecked = ThemeManager.Current == AppTheme.Light;
            DarkThemeOption.IsChecked = ThemeManager.Current == AppTheme.Dark;
            AnimationsCheck.IsChecked = ThemeManager.AnimationsEnabled;
            AppearanceHint.Text = string.Empty;
            _appearanceLoading = false;

            if (App.StartupMaintenance is { } startup)
                SetIntegrityState(startup.IntegrityOk, startup.IntegrityMessage);

            var info = new FileInfo(AppServices.DatabasePath);
            SizeText.Text = info.Exists ? FormatSize(info.Length) : "—";

            var backups = await AppServices.Maintenance.GetBackupsAsync();
            BackupsGrid.ItemsSource = backups;
            BackupEmptyPanel.Visibility = backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LastBackupText.Text = backups.Count == 0 ? "—" : backups[0].CreatedAt.ToString("yyyy/MM/dd HH:mm");

            var accounts = await AppServices.Accounts.GetAllAsync();
            var parties = await AppServices.Parties.GetAllAsync();
            var invoices = await AppServices.Invoices.GetAllAsync();
            var journals = await AppServices.Journals.GetAllAsync();
            AccountsCountText.Text = UiFormat.Number(accounts.Count);
            PartiesCountText.Text = UiFormat.Number(parties.Count);
            InvoicesCountText.Text = UiFormat.Number(invoices.Count);
            JournalsCountText.Text = UiFormat.Number(journals.Count);
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری تنظیمات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceLoading) return;
        var theme = DarkThemeOption.IsChecked == true ? AppTheme.Dark : AppTheme.Light;
        ThemeManager.Apply(theme);
        await SaveAppearanceAsync("حالت ظاهری ذخیره شد.");
    }

    private async void Animations_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceLoading) return;
        ThemeManager.SetAnimations(AnimationsCheck.IsChecked == true);
        await SaveAppearanceAsync("تنظیم انیمیشن ذخیره شد.");
    }

    private async Task SaveAppearanceAsync(string message)
    {
        AppearanceHint.Text = "در حال ذخیره...";
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(ThemeManager.ToSettings());
            AppearanceHint.Text = message;
        }
        catch (Exception ex)
        {
            AppearanceHint.Text = "ذخیره نشد";
            UiMessage.Error("ذخیره تنظیمات ظاهری ناموفق بود:\n" + ex.Message);
        }
    }

    private static string Get(IReadOnlyDictionary<string, string> settings, string key) =>
        settings.TryGetValue(key, out var value) ? value : string.Empty;

    private static string FormatSize(long bytes) => bytes switch
    {
        >= 1024 * 1024 => UiFormat.Number((decimal)bytes / 1024 / 1024) + " مگابایت",
        >= 1024 => UiFormat.Number((decimal)bytes / 1024) + " کیلوبایت",
        _ => UiFormat.Number(bytes) + " بایت"
    };

    private async void SaveCompany_Click(object sender, RoutedEventArgs e)
    {
        SaveCompanyButton.IsEnabled = false;
        CompanySaveHint.Text = "در حال ذخیره...";
        try
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["company_name"] = CompanyNameBox.Text,
                ["company_phone"] = CompanyPhoneBox.Text,
                ["company_economic_code"] = CompanyEconomicCodeBox.Text,
                ["company_address"] = CompanyAddressBox.Text,
                ["invoice_footer"] = InvoiceFooterBox.Text
            };
            await AppServices.Maintenance.SaveSettingsAsync(values);
            CompanySaveHint.Text = "اطلاعات ذخیره شد.";
            if (System.Windows.Application.Current.MainWindow is MainWindow main)
                main.ApplyBusinessIdentity(CompanyNameBox.Text);
        }
        catch (Exception ex)
        {
            CompanySaveHint.Text = string.Empty;
            UiMessage.Error("ذخیره اطلاعات کسب‌وکار ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            SaveCompanyButton.IsEnabled = true;
        }
    }

    private async void Backup_Click(object sender, RoutedEventArgs e)
    {
        IsEnabled = false;
        try
        {
            var path = await AppServices.Maintenance.CreateBackupAsync("manual");
            UiMessage.Info("نسخه پشتیبان با موفقیت ایجاد شد:\n" + path, "پشتیبان‌گیری");
            IsEnabled = true;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("ایجاد نسخه پشتیبان با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "ذخیره نسخه پشتیبان در محل دلخواه",
            Filter = "فایل پایگاه داده (*.db)|*.db|همه فایل‌ها (*.*)|*.*",
            FileName = $"dakhl-backup-{DateTime.Now:yyyyMMdd-HHmmss}.db",
            InitialDirectory = BackupFolder(),
            AddExtension = true,
            DefaultExt = ".db",
            OverwritePrompt = true
        };
        if (dialog.ShowDialog() != true) return;

        IsEnabled = false;
        try
        {
            var backup = await AppServices.Maintenance.CreateBackupAsync("export");
            File.Copy(backup, dialog.FileName, true);
            IsEnabled = true;
            UiMessage.Info("نسخه پشتیبان با موفقیت در مسیر انتخاب‌شده ذخیره شد:\n" + dialog.FileName, "پشتیبان‌گیری");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("ذخیره نسخه پشتیبان در محل دلخواه ناموفق بود:\n" + ex.Message);
        }
    }

    private async void RestoreFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "انتخاب فایل پشتیبان برای بازیابی",
            Filter = "فایل پایگاه داده (*.db;*.sqlite;*.bak)|*.db;*.sqlite;*.bak|همه فایل‌ها (*.*)|*.*",
            InitialDirectory = BackupFolder(),
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;
        await RestoreAsync(dialog.FileName);
    }

    private async void RestoreSelected_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        await RestoreAsync(path);
    }

    private async Task RestoreAsync(string path)
    {
        if (!File.Exists(path))
        {
            UiMessage.Error("فایل پشتیبان پیدا نشد.");
            return;
        }
        if (!UiMessage.Confirm(
                "داده‌های فعلی با محتوای این فایل پشتیبان جایگزین می‌شوند:\n" + Path.GetFileName(path) +
                "\n\nپیش از بازیابی، به‌صورت خودکار از داده فعلی نسخه پشتیبان ساخته می‌شود. ادامه می‌دهید؟",
                "بازیابی اطلاعات")) return;

        IsEnabled = false;
        try
        {
            var result = await AppServices.Maintenance.RestoreAsync(path);
            IsEnabled = true;
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "بازیابی اطلاعات انجام نشد.");
                return;
            }
            UiMessage.Info("بازیابی اطلاعات با موفقیت انجام شد.\n\nنسخه پشتیبان خودکار از داده قبلی:\n" + result.Value,
                "بازیابی اطلاعات");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("بازیابی اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void DeleteBackup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        if (!UiMessage.Confirm("این نسخه پشتیبان برای همیشه حذف شود؟\n" + Path.GetFileName(path), "حذف پشتیبان"))
            return;
        try
        {
            File.Delete(path);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("حذف نسخه پشتیبان ناموفق بود:\n" + ex.Message);
        }
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!UiMessage.Confirm(
                "هشدار: تمام فاکتورها، اسناد حسابداری، تراکنش‌ها، چک‌ها، اقساط، طرف‌حساب‌ها و اطلاعات کسب‌وکار پاک می‌شوند.\n\n" +
                "فقط حساب‌های پایه، بانک/صندوق پیش‌فرض و کالاهای نمونه بازسازی می‌شوند.\n" +
                "پیش از ریست، یک نسخه پشتیبان خودکار ساخته می‌شود.\n\nادامه می‌دهید؟",
                "ریست کلی داده‌ها")) return;

        if (!UiMessage.Confirm(
                "این آخرین تایید است.\nآیا از ریست کامل داده‌ها مطمئن هستید؟",
                "تایید نهایی ریست")) return;

        IsEnabled = false;
        try
        {
            var result = await AppServices.Maintenance.ResetAllAsync();
            IsEnabled = true;
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ریست داده‌ها انجام نشد.");
                return;
            }
            CompanySaveHint.Text = string.Empty;
            UiMessage.Info("ریست کلی انجام شد و اطلاعات پایه بازسازی شدند.\n\nنسخه پشتیبان خودکار قبل از ریست:\n" + result.Value,
                "ریست کلی");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("ریست داده‌ها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void SaveAutoBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!int.TryParse(RetentionBox.Text?.Trim(), out var retention) || retention < 3 || retention > 500)
        {
            UiMessage.Error("تعداد نسخه‌های نگهداری‌شده باید عددی بین ۳ و ۵۰۰ باشد.");
            RetentionBox.Focus();
            return;
        }

        SaveAutoBackupButton.IsEnabled = false;
        try
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["auto_backup_enabled"] = AutoBackupCheck.IsChecked == true ? "true" : "false",
                ["backup_retention"] = retention.ToString()
            };
            await AppServices.Maintenance.SaveSettingsAsync(values);
            var pruned = AppServices.Maintenance.PruneBackups(retention);
            AutoBackupHint.Text = pruned > 0
                ? $"تنظیمات ذخیره شد و {pruned} نسخه قدیمی پاک‌سازی شد."
                : "تنظیمات پشتیبان خودکار ذخیره شد.";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره تنظیمات پشتیبان خودکار ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            SaveAutoBackupButton.IsEnabled = true;
        }
    }

    private async void CheckIntegrity_Click(object sender, RoutedEventArgs e)
    {
        CheckIntegrityButton.IsEnabled = false;
        IntegrityText.Text = "در حال بررسی...";
        try
        {
            var result = await AppServices.Maintenance.CheckIntegrityAsync();
            SetIntegrityState(result.Success, result.Error ?? "ok");
            if (result.Success)
                UiMessage.Info("پایگاه داده سالم است و هیچ خطایی پیدا نشد.", "بررسی سلامت");
            else
                UiMessage.Error("بررسی سلامت پایگاه داده مشکل پیدا کرد:\n" + (result.Error ?? "نامشخص"));
        }
        catch (Exception ex)
        {
            SetIntegrityState(false, ex.Message);
            UiMessage.Error("بررسی سلامت پایگاه داده ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            CheckIntegrityButton.IsEnabled = true;
        }
    }

    private void SetIntegrityState(bool ok, string message)
    {
        if (IntegrityText is null) return;
        IntegrityText.Text = ok ? "سالم" : "مشکل";
        IntegrityText.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
        if (IntegrityDot is not null)
            IntegrityDot.Fill = (System.Windows.Media.Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
        IntegrityText.ToolTip = ok ? "سلامت پایگاه داده تایید شد." : message;
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            var folder = AppServices.Maintenance.BackupFolderPath;
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo("explorer.exe", folder) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            UiMessage.Error("بازکردن پوشه با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private static string BackupFolder() => AppServices.Maintenance.BackupFolderPath;

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
}