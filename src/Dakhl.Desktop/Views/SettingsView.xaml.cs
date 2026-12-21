using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;
using PinHasher = Dakhl.Infrastructure.Security.PinHasher;
using Microsoft.Win32;

namespace Dakhl.Desktop.Views;

public partial class SettingsView : UserControl, IRefreshablePage
{
    private bool _appearanceLoading;
    private string? _companyLogo;
    private DateTime? _fiscalLock;

    public SettingsView()
    {
        InitializeComponent();
        DatabasePathText.Text = Dakhl.Domain.FaText.Digits(AppServices.DatabasePath);
        VersionText.Text = Dakhl.Domain.FaText.Digits(Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0");
        Loaded += async (_, _) => await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            CompanyNameBox.Text = Dakhl.Domain.FaText.Digits(Get(settings, "company_name"));
            CompanyPhoneBox.Text = Dakhl.Domain.FaText.Digits(Get(settings, "company_phone"));
            CompanyEconomicCodeBox.Text = Dakhl.Domain.FaText.Digits(Get(settings, "company_economic_code"));
            CompanyAddressBox.Text = Dakhl.Domain.FaText.Digits(Get(settings, "company_address"));
            InvoiceFooterBox.Text = Dakhl.Domain.FaText.Digits(Get(settings, "invoice_footer"));
            _companyLogo = string.IsNullOrWhiteSpace(Get(settings, "company_logo"))
                ? null
                : Get(settings, "company_logo");
            UpdateCompanyLogoPreview();
            var pt = Get(settings, "print_template");
            PrintTemplateCombo.SelectedIndex = string.Equals(pt, "compact", StringComparison.OrdinalIgnoreCase) ? 1 : 0;

            _fiscalLock = DateTime.TryParseExact(Get(settings, "fiscal_lock_date"), "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var lockDate)
                ? lockDate.Date
                : null;
            FiscalLockDatePicker.SelectedDate = _fiscalLock;
            UpdateFiscalLockUi();
            if (System.Windows.Application.Current.MainWindow is MainWindow main)
                main.ApplyBusinessIdentity(CompanyNameBox.Text);

            AutoBackupCheck.IsChecked = !string.Equals(Get(settings, "auto_backup_enabled"), "false",
                StringComparison.OrdinalIgnoreCase);
            var retention = Get(settings, "backup_retention");
            RetentionBox.Text = string.IsNullOrWhiteSpace(retention) ? "۳۰" : Dakhl.Domain.FaText.Digits(retention);
            BackupFolderText.Text = Dakhl.Domain.FaText.Digits(AppServices.Maintenance.BackupFolderPath);

            _appearanceLoading = true;
            LightThemeOption.IsChecked = ThemeManager.Current == AppTheme.Light;
            DarkThemeOption.IsChecked = ThemeManager.Current == AppTheme.Dark;
            AnimationsCheck.IsChecked = ThemeManager.AnimationsEnabled;
            MenuVerticalOption.IsChecked = ThemeManager.MenuLayout == MenuLayoutKind.Vertical;
            MenuHorizontalOption.IsChecked = ThemeManager.MenuLayout == MenuLayoutKind.Horizontal;
            UpdateHomeBackgroundPreview();
            AppearanceHint.Text = string.Empty;
            _appearanceLoading = false;

            PinStatusText.Text = AccessControl.CurrentUser is { HasPin: true }
                ? "این حساب کاربری رمز عبور دارد؛ هنگام ورود به برنامه رمز خواسته می‌شود."
                : "این حساب کاربری رمز عبور ندارد؛ برای ورود رمزی خواسته نمی‌شود.";
            CurrentUserStatusText.Text = AccessControl.CurrentUser is { } current
                ? Dakhl.Domain.FaText.Digits($"کاربر فعلی: {current.DisplayName} ({current.RoleName})")
                : "";
            ManageUsersButtonVisibility();

            if (App.StartupMaintenance is { } startup)
                SetIntegrityState(startup.IntegrityOk, startup.IntegrityMessage);

            var info = new FileInfo(AppServices.DatabasePath);
            SizeText.Text = info.Exists ? FormatSize(info.Length) : "—";

            var backups = await AppServices.Maintenance.GetBackupsAsync();
            BackupsGrid.ItemsSource = backups;
            BackupEmptyPanel.Visibility = backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LastBackupText.Text = backups.Count == 0 ? "—" : UiFormat.DateTimeShort(backups[0].CreatedAt);

            var sync = await AppServices.Sync.GetSettingsAsync();
            SyncEnabledCheck.IsChecked = sync.Enabled;
            SyncOwnerBox.Text = Dakhl.Domain.FaText.Digits(sync.Owner);
            SyncRepoBox.Text = Dakhl.Domain.FaText.Digits(sync.Repository);
            SyncBranchBox.Text = Dakhl.Domain.FaText.Digits(sync.Branch);
            SyncPathBox.Text = Dakhl.Domain.FaText.Digits(sync.DataPath);
            SyncAutoPushCheck.IsChecked = sync.AutoPushOnExit;
            SyncAutoPullCheck.IsChecked = sync.AutoPullOnStartup;
            SyncAskBeforePushCheck.IsChecked = sync.AskBeforePush;
            SyncTokenBox.Clear();
            SyncPasswordBox.Clear();
            await UpdateSyncStatusAsync(sync);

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

    private async void MenuLayout_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceLoading) return;
        var layout = MenuHorizontalOption.IsChecked == true
            ? MenuLayoutKind.Horizontal
            : MenuLayoutKind.Vertical;
        ThemeManager.SetMenuLayout(layout);
        await SaveAppearanceAsync("چیدمان منو ذخیره شد.");
    }

    private async Task<bool> SaveAppearanceAsync(string message)
    {
        AppearanceHint.Text = "در حال ذخیره...";
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(ThemeManager.ToSettings());
            AppearanceHint.Text = message;
            return true;
        }
        catch (Exception ex)
        {
            AppearanceHint.Text = "ذخیره نشد";
            UiMessage.Error("ذخیره تنظیمات ظاهری ناموفق بود:\n" + ex.Message);
            return false;
        }
    }

    private void UpdateHomeBackgroundPreview()
    {
        var hasCustomImage = ThemeManager.HomeBackground is not null &&
                             HomeBackgroundStore.Resolve(ThemeManager.HomeBackground) is not null;
        var image = HomeBackgroundStore.Load(ThemeManager.HomeBackground, 480)
                    ?? HomeBackgroundStore.LoadDefault(480);
        if (image is null)
        {
            HomeBackgroundPreview.Background = null;
            HomeBackgroundPlaceholder.Visibility = Visibility.Visible;
            RemoveHomeBackgroundButton.IsEnabled = false;
            ChooseHomeBackgroundButton.Content = "انتخاب تصویر";
            return;
        }

        HomeBackgroundPreview.Background = new ImageBrush(image)
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center
        };
        HomeBackgroundPlaceholder.Visibility = Visibility.Collapsed;
        RemoveHomeBackgroundButton.IsEnabled = hasCustomImage;
        ChooseHomeBackgroundButton.Content = hasCustomImage ? "تغییر تصویر" : "انتخاب تصویر";
    }

    private async void ChooseHomeBackground_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "انتخاب تصویر پس‌زمینه صفحه اصلی",
            Filter = "تصاویر (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|همه فایل‌ها (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        if (!HomeBackgroundStore.CanDecode(dialog.FileName))
        {
            UiMessage.Error("فایل انتخاب‌شده یک تصویر معتبر نیست.");
            return;
        }

        ChooseHomeBackgroundButton.IsEnabled = false;
        try
        {
            var name = HomeBackgroundStore.Import(dialog.FileName);
            ThemeManager.SetHomeBackground(name);
            UpdateHomeBackgroundPreview();
            if (await SaveAppearanceAsync("پس‌زمینه صفحه اصلی ذخیره شد."))
                HomeBackgroundStore.Prune(name);
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت تصویر پس‌زمینه ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            ChooseHomeBackgroundButton.IsEnabled = true;
        }
    }

    private async void RemoveHomeBackground_Click(object sender, RoutedEventArgs e)
    {
        if (ThemeManager.HomeBackground is null) return;

        RemoveHomeBackgroundButton.IsEnabled = false;
        try
        {
            ThemeManager.SetHomeBackground(null);
            UpdateHomeBackgroundPreview();
            if (await SaveAppearanceAsync("تصویر دلخواه حذف شد؛ تصویر پیش‌فرض بازگشت."))
                HomeBackgroundStore.Prune(null);
        }
        catch (Exception ex)
        {
            UiMessage.Error("حذف تصویر پس‌زمینه ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            RemoveHomeBackgroundButton.IsEnabled = ThemeManager.HomeBackground is not null;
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

    private async void SavePin_Click(object sender, RoutedEventArgs e)
    {
        var pin = NewPinBox.Password?.Trim() ?? "";
        var confirm = ConfirmPinBox.Password?.Trim() ?? "";
        if (pin.Length < 4)
        {
            UiMessage.Error("رمز عبور باید حداقل ۴ کاراکتر باشد.");
            return;
        }
        if (!string.Equals(pin, confirm, StringComparison.Ordinal))
        {
            UiMessage.Error("رمز عبور و تکرار آن یکسان نیست.");
            return;
        }

        SavePinButton.IsEnabled = false;
        try
        {
            if (AccessControl.CurrentUser is not { } current)
            {
                UiMessage.Error("کاربر فعالی مشخص نیست.");
                return;
            }
            var result = await AppServices.Users.SetPinAsync(current.Id, pin);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره رمز عبور ناموفق بود.");
                return;
            }
            current.PinHash = "updated";
            NewPinBox.Clear();
            ConfirmPinBox.Clear();
            PinStatusText.Text = "رمز عبور این حساب کاربری ذخیره شد.";
            UiMessage.Info("رمز عبور کاربر ذخیره شد.", "امنیت");
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره رمز عبور ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            SavePinButton.IsEnabled = true;
        }
    }

    private async void RemovePin_Click(object sender, RoutedEventArgs e)
    {
        if (!UiMessage.Confirm("رمز عبور کاربر فعلی حذف شود؟ از این پس این کاربر بدون رمز وارد می‌شود.")) return;
        try
        {
            if (AccessControl.CurrentUser is not { } current) return;
            var result = await AppServices.Users.SetPinAsync(current.Id, null);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "حذف رمز عبور ناموفق بود.");
                return;
            }
            current.PinHash = null;
            NewPinBox.Clear();
            ConfirmPinBox.Clear();
            PinStatusText.Text = "این حساب کاربری رمز عبور ندارد.";
            UiMessage.Info("رمز عبور حذف شد.", "امنیت");
        }
        catch (Exception ex)
        {
            UiMessage.Error("حذف رمز عبور ناموفق بود:\n" + ex.Message);
        }
    }

    private void ManageUsersButtonVisibility()
    {
        if (ManageUsersButton is not null)
            ManageUsersButton.Visibility = AccessControl.Can(Permission.ManageUsers) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ManageUsers_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageUsers)) return;
        new Dialogs.UsersWindow { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private void UpdateCompanyLogoPreview()
    {
        var image = BrandingStore.Load(_companyLogo, 240);
        CompanyLogoPreview.Source = image;
        CompanyLogoPlaceholder.Visibility = image is null ? Visibility.Visible : Visibility.Collapsed;
        RemoveCompanyLogoButton.IsEnabled = image is not null;
    }

    private async void ChooseCompanyLogo_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "انتخاب لوگوی کسب‌وکار",
            Filter = "تصاویر (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|همه فایل‌ها (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        if (!BrandingStore.CanDecode(dialog.FileName))
        {
            UiMessage.Error("فایل انتخاب‌شده یک تصویر معتبر نیست.");
            return;
        }

        ChooseCompanyLogoButton.IsEnabled = false;
        try
        {
            var name = BrandingStore.Import(dialog.FileName);
            _companyLogo = name;
            UpdateCompanyLogoPreview();
            await AppServices.Maintenance.SaveSettingsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["company_logo"] = name
            });
            BrandingStore.Prune(name);
            CompanySaveHint.Text = "لوگو ذخیره شد و در فاکتور چاپی نمایش داده می‌شود.";
        }
        catch (Exception ex)
        {
            CompanySaveHint.Text = string.Empty;
            UiMessage.Error("ثبت لوگو ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            ChooseCompanyLogoButton.IsEnabled = true;
        }
    }

    private async void RemoveCompanyLogo_Click(object sender, RoutedEventArgs e)
    {
        if (_companyLogo is null) return;

        RemoveCompanyLogoButton.IsEnabled = false;
        try
        {
            _companyLogo = null;
            UpdateCompanyLogoPreview();
            await AppServices.Maintenance.SaveSettingsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["company_logo"] = ""
            });
            BrandingStore.Prune(null);
            CompanySaveHint.Text = "لوگو حذف شد.";
        }
        catch (Exception ex)
        {
            UiMessage.Error("حذف لوگو ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            RemoveCompanyLogoButton.IsEnabled = BrandingStore.Load(_companyLogo, 240) is not null;
        }
    }

    private void UpdateFiscalLockUi()
    {
        if (_fiscalLock is { } date)
        {
            FiscalLockStatusText.Text = "قفل تا " + UiFormat.Date(date);
            FiscalLockHint.Text = "ثبت، ویرایش و حذف اسناد و فاکتورها با تاریخ مساوی یا قبل از "
                                  + UiFormat.Date(date) + " مسدود است. برای تغییر، تاریخ جدید را اعمال کنید.";
            ClearFiscalLockButton.IsEnabled = true;
        }
        else
        {
            FiscalLockStatusText.Text = "قفل غیرفعال";
            FiscalLockHint.Text = "برای فعال‌سازی، تاریخ پایان دوره بسته‌شده را انتخاب و «اعمال قفل» را بزنید.";
            ClearFiscalLockButton.IsEnabled = false;
        }
    }

    private void FiscalLockDate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (FiscalLockDatePicker.SelectedDate is { } date)
            FiscalLockHint.Text = "تاریخ انتخابی: " + UiFormat.Date(date)
                                  + " — برای اعمال، دکمه «اعمال قفل» را بزنید.";
    }

    private async void SaveFiscalLock_Click(object sender, RoutedEventArgs e)
    {
        if (FiscalLockDatePicker.SelectedDate is not { } date)
        {
            UiMessage.Error("ابتدا تاریخ قفل را انتخاب کنید.");
            return;
        }

        if (!UiMessage.Confirm(
                $"از این پس ثبت، ویرایش و حذف اسناد با تاریخ {UiFormat.Date(date)} یا قبل از آن ممکن نیست.\n\nاعمال شود؟",
                "قفل دوره مالی"))
            return;

        SaveFiscalLockButton.IsEnabled = false;
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["fiscal_lock_date"] = date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            });
            _fiscalLock = date.Date;
            UpdateFiscalLockUi();
            FiscalLockHint.Text = "قفل دوره مالی اعمال شد.";
        }
        catch (Exception ex)
        {
            UiMessage.Error("اعمال قفل دوره مالی ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            SaveFiscalLockButton.IsEnabled = true;
        }
    }

    private async void ClearFiscalLock_Click(object sender, RoutedEventArgs e)
    {
        if (_fiscalLock is null) return;
        if (!UiMessage.Confirm("قفل دوره مالی برداشته شود؟ پس از آن ویرایش اسناد قدیمی مجاز می‌شود.", "قفل دوره مالی"))
            return;

        ClearFiscalLockButton.IsEnabled = false;
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["fiscal_lock_date"] = ""
            });
            _fiscalLock = null;
            UpdateFiscalLockUi();
            FiscalLockHint.Text = "قفل دوره مالی برداشته شد.";
        }
        catch (Exception ex)
        {
            UiMessage.Error("برداشتن قفل ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            ClearFiscalLockButton.IsEnabled = _fiscalLock is not null;
        }
    }

    private async void SaveCompany_Click(object sender, RoutedEventArgs e)
    {
        SaveCompanyButton.IsEnabled = false;
        CompanySaveHint.Text = "در حال ذخیره...";
        try
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["company_name"] = Dakhl.Domain.FaText.NormalizeDigits(CompanyNameBox.Text).Trim(),
                ["company_phone"] = Dakhl.Domain.FaText.NormalizeDigits(CompanyPhoneBox.Text).Trim(),
                ["company_economic_code"] = Dakhl.Domain.FaText.NormalizeDigits(CompanyEconomicCodeBox.Text).Trim(),
                ["company_address"] = Dakhl.Domain.FaText.NormalizeDigits(CompanyAddressBox.Text).Trim(),
                ["invoice_footer"] = Dakhl.Domain.FaText.NormalizeDigits(InvoiceFooterBox.Text).Trim(),
                ["company_logo"] = _companyLogo ?? "",
                ["print_template"] = (PrintTemplateCombo.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "formal"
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
        if (!AccessControl.Require(Permission.ManageSettings)) return;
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
        if (!AccessControl.Require(Permission.ManageSettings)) return;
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
        if (!AccessControl.Require(Permission.BackupRestore)) return;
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
        if (!AccessControl.Require(Permission.BackupRestore)) return;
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
        if (!AccessControl.Require(Permission.BackupRestore)) return;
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
        if (!AccessControl.Require(Permission.BackupRestore)) return;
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
            ThemeManager.SetHomeBackground(null);
            HomeBackgroundStore.Prune(null);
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
        if (!UiFormat.TryParseInt(RetentionBox.Text, out var retention) || retention < 3 || retention > 500)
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
                ? $"تنظیمات ذخیره شد و {UiFormat.Number(pruned)} نسخه قدیمی پاک‌سازی شد."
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

    private SyncSettings ReadSyncSettings() => new()
    {
        Enabled = SyncEnabledCheck.IsChecked == true,
        Owner = Dakhl.Domain.FaText.NormalizeDigits(SyncOwnerBox.Text).Trim(),
        Repository = Dakhl.Domain.FaText.NormalizeDigits(SyncRepoBox.Text).Trim(),
        Branch = Dakhl.Domain.FaText.NormalizeDigits(SyncBranchBox.Text).Trim(),
        DataPath = Dakhl.Domain.FaText.NormalizeDigits(SyncPathBox.Text).Trim(),
        AutoPushOnExit = SyncAutoPushCheck.IsChecked != false,
        AutoPullOnStartup = SyncAutoPullCheck.IsChecked != false,
        AskBeforePush = SyncAskBeforePushCheck.IsChecked == true,
        Token = SyncTokenBox.Password,
        Password = SyncPasswordBox.Password
    };

    private async Task<bool> SaveSyncAsync(bool showSuccess)
    {
        SaveSyncButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Sync.SaveSettingsAsync(ReadSyncSettings());
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره تنظیمات همگام‌سازی ناموفق بود.");
                return false;
            }

            SyncTokenBox.Clear();
            SyncPasswordBox.Clear();
            var sync = await AppServices.Sync.GetSettingsAsync();
            await UpdateSyncStatusAsync(sync);
            if (showSuccess)
                UiMessage.Info("تنظیمات همگام‌سازی با گیت‌هاب ذخیره شد.");
            return true;
        }
        finally
        {
            SaveSyncButton.IsEnabled = true;
        }
    }

    private async Task UpdateSyncStatusAsync(SyncSettings sync)
    {
        var status = await AppServices.Sync.GetStatusAsync();
        var parts = new List<string>();
        if (!sync.Enabled)
            parts.Add("همگام‌سازی غیرفعال است.");
        else if (!sync.IsConfigured)
            parts.Add("برای فعال‌سازی، توکن و رمز رمزنگاری را کامل کنید.");
        else
            parts.Add($"متصل به {sync.Owner}/{sync.Repository} · شاخه {sync.Branch}");

        parts.Add(status.LastSyncText);
        if (!string.IsNullOrWhiteSpace(status.CommitText)) parts.Add(status.CommitText);
        if (!string.IsNullOrWhiteSpace(status.LastError)) parts.Add("آخرین خطا: " + status.LastError);
        SyncStatusText.Text = Dakhl.Domain.FaText.Digits(string.Join("  ·  ", parts));
    }

    private async void SaveSync_Click(object sender, RoutedEventArgs e) => await SaveSyncAsync(true);

    private async void TestSync_Click(object sender, RoutedEventArgs e)
    {
        TestSyncButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Sync.TestConnectionAsync(ReadSyncSettings());
            if (result.Success)
                UiMessage.Info("اتصال به مخزن گیت‌هاب برقرار است.");
            else
                UiMessage.Error(result.Error ?? "آزمایش اتصال ناموفق بود.");
        }
        finally
        {
            TestSyncButton.IsEnabled = true;
        }
    }

    private async void SyncPushNow_Click(object sender, RoutedEventArgs e)
    {
        if (!await SaveSyncAsync(false)) return;
        SyncPushButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Sync.PushAsync("manual-sync", force: true);
            if (result.Success)
            {
                UiMessage.Info(result.Value ?? "نسخه پشتیبان به گیت‌هاب ارسال شد.");
                await RefreshAsync();
            }
            else
            {
                UiMessage.Error(result.Error ?? "ارسال به گیت‌هاب ناموفق بود.");
            }
        }
        finally
        {
            SyncPushButton.IsEnabled = true;
        }
    }

    private async void SyncPullNow_Click(object sender, RoutedEventArgs e)
    {
        var answer = MessageBox.Show(
            "داده‌های فعلی با آخرین نسخه موجود روی گیت‌هاب جایگزین می‌شود.\n" +
            "پیش از جایگزینی، به‌صورت خودکار از داده فعلی نسخه پشتیبان ساخته می‌شود.\n\n" +
            "ادامه می‌دهید؟",
            "دریافت از گیت‌هاب", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        if (answer != MessageBoxResult.Yes) return;

        if (!await SaveSyncAsync(false)) return;
        SyncPullButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Sync.PullAsync(force: true);
            if (result.Success)
            {
                UiMessage.Info((result.Value ?? "داده‌ها بازیابی شد.") +
                               "\nبرای به‌روز شدن همه صفحه‌ها، برنامه را یک‌بار ببندید و دوباره باز کنید.");
                await RefreshAsync();
            }
            else
            {
                UiMessage.Error(result.Error ?? "دریافت از گیت‌هاب ناموفق بود.");
            }
        }
        finally
        {
            SyncPullButton.IsEnabled = true;
        }
    }

    private async void CheckUpdate_Click(object sender, RoutedEventArgs e)
    {
        CheckUpdateButton.IsEnabled = false;
        UpdateStatusText.Text = "در حال بررسی نسخه جدید...";
        try
        {
            var info = await AppUpdateService.CheckAsync();
            if (!info.IsUpdateAvailable)
            {
                UpdateStatusText.Text = Dakhl.Domain.FaText.Digits($"شما آخرین نسخه را دارید (نسخه {info.CurrentVersion}).");
                UiMessage.Info(UpdateStatusText.Text, "به‌روزرسانی");
                return;
            }

            var message = $"نسخه جدید منتشر شده است.\n\nنسخه فعلی: {info.CurrentVersion}\nنسخه جدید: {info.LatestVersion}\n\nفایل نصب دانلود و اجرا شود؟";
            var answer = MessageBox.Show(
                Dakhl.Domain.FaText.Digits(message),
                "به‌روزرسانی برنامه",
                MessageBoxButton.YesNo,
                MessageBoxImage.Information,
                MessageBoxResult.Yes,
                MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
            if (answer != MessageBoxResult.Yes)
            {
                UpdateStatusText.Text = Dakhl.Domain.FaText.Digits($"نسخه جدید ({info.LatestVersion}) موجود است اما نصب نشد.");
                return;
            }

            if (string.IsNullOrWhiteSpace(info.DownloadUrl))
            {
                UpdateStatusText.Text = "فایل نصب در انتشار گیت‌هاب پیدا نشد. صفحه انتشار باز می‌شود.";
                AppUpdateService.OpenReleasePage(info.ReleasePageUrl);
                return;
            }

            var progress = new Progress<int>(percent =>
            {
                UpdateStatusText.Text = Dakhl.Domain.FaText.Digits($"در حال دانلود نسخه {info.LatestVersion}... {percent}%");
            });
            UpdateStatusText.Text = Dakhl.Domain.FaText.Digits($"در حال دانلود نسخه {info.LatestVersion}...");
            var installerPath = await AppUpdateService.DownloadInstallerAsync(info, progress);
            UpdateStatusText.Text = Dakhl.Domain.FaText.Digits($"دانلود کامل شد. در حال اجرای نصب نسخه {info.LatestVersion}...");
            AppUpdateService.LaunchInstallerAndExit(installerPath);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = "بررسی/دریافت به‌روزرسانی ناموفق بود.";
            UiMessage.Error("به‌روزرسانی انجام نشد:\n" + ex.Message, "به‌روزرسانی");
        }
        finally
        {
            CheckUpdateButton.IsEnabled = true;
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
}
