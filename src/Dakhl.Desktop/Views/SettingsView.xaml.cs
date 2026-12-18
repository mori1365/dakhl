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
            RetentionBox.Text = string.IsNullOrWhiteSpace(retention) ? "Û³Û°" : Dakhl.Domain.FaText.Digits(retention);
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

            PinStatusText.Text = string.IsNullOrWhiteSpace(Get(settings, "security_pin"))
                ? "Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ ÙØ¹Ø§Ù„ Ù†ÛŒØ³Øª."
                : "Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ ÙØ¹Ø§Ù„ Ø§Ø³ØªØ› Ù‡Ù†Ú¯Ø§Ù… Ø§Ø¬Ø±Ø§ÛŒ Ø¨Ø¹Ø¯ÛŒ Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ø®ÙˆØ§Ø³ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.";

            if (App.StartupMaintenance is { } startup)
                SetIntegrityState(startup.IntegrityOk, startup.IntegrityMessage);

            var info = new FileInfo(AppServices.DatabasePath);
            SizeText.Text = info.Exists ? FormatSize(info.Length) : "â€”";

            var backups = await AppServices.Maintenance.GetBackupsAsync();
            BackupsGrid.ItemsSource = backups;
            BackupEmptyPanel.Visibility = backups.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            LastBackupText.Text = backups.Count == 0 ? "â€”" : UiFormat.DateTimeShort(backups[0].CreatedAt);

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
            UiMessage.Error("Ø¨Ø§Ø±Ú¯Ø°Ø§Ø±ÛŒ ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
    }

    private async void Theme_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceLoading) return;
        var theme = DarkThemeOption.IsChecked == true ? AppTheme.Dark : AppTheme.Light;
        ThemeManager.Apply(theme);
        await SaveAppearanceAsync("Ø­Ø§Ù„Øª Ø¸Ø§Ù‡Ø±ÛŒ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.");
    }

    private async void Animations_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceLoading) return;
        ThemeManager.SetAnimations(AnimationsCheck.IsChecked == true);
        await SaveAppearanceAsync("ØªÙ†Ø¸ÛŒÙ… Ø§Ù†ÛŒÙ…ÛŒØ´Ù† Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.");
    }

    private async void MenuLayout_Changed(object sender, RoutedEventArgs e)
    {
        if (_appearanceLoading) return;
        var layout = MenuHorizontalOption.IsChecked == true
            ? MenuLayoutKind.Horizontal
            : MenuLayoutKind.Vertical;
        ThemeManager.SetMenuLayout(layout);
        await SaveAppearanceAsync("Ú†ÛŒØ¯Ù…Ø§Ù† Ù…Ù†Ùˆ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.");
    }

    private async Task<bool> SaveAppearanceAsync(string message)
    {
        AppearanceHint.Text = "Ø¯Ø± Ø­Ø§Ù„ Ø°Ø®ÛŒØ±Ù‡...";
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(ThemeManager.ToSettings());
            AppearanceHint.Text = message;
            return true;
        }
        catch (Exception ex)
        {
            AppearanceHint.Text = "Ø°Ø®ÛŒØ±Ù‡ Ù†Ø´Ø¯";
            UiMessage.Error("Ø°Ø®ÛŒØ±Ù‡ ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ø¸Ø§Ù‡Ø±ÛŒ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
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
            ChooseHomeBackgroundButton.Content = "Ø§Ù†ØªØ®Ø§Ø¨ ØªØµÙˆÛŒØ±";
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
        ChooseHomeBackgroundButton.Content = hasCustomImage ? "ØªØºÛŒÛŒØ± ØªØµÙˆÛŒØ±" : "Ø§Ù†ØªØ®Ø§Ø¨ ØªØµÙˆÛŒØ±";
    }

    private async void ChooseHomeBackground_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Ø§Ù†ØªØ®Ø§Ø¨ ØªØµÙˆÛŒØ± Ù¾Ø³â€ŒØ²Ù…ÛŒÙ†Ù‡ ØµÙØ­Ù‡ Ø§ØµÙ„ÛŒ",
            Filter = "ØªØµØ§ÙˆÛŒØ± (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Ù‡Ù…Ù‡ ÙØ§ÛŒÙ„â€ŒÙ‡Ø§ (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        if (!HomeBackgroundStore.CanDecode(dialog.FileName))
        {
            UiMessage.Error("ÙØ§ÛŒÙ„ Ø§Ù†ØªØ®Ø§Ø¨â€ŒØ´Ø¯Ù‡ ÛŒÚ© ØªØµÙˆÛŒØ± Ù…Ø¹ØªØ¨Ø± Ù†ÛŒØ³Øª.");
            return;
        }

        ChooseHomeBackgroundButton.IsEnabled = false;
        try
        {
            var name = HomeBackgroundStore.Import(dialog.FileName);
            ThemeManager.SetHomeBackground(name);
            UpdateHomeBackgroundPreview();
            if (await SaveAppearanceAsync("Ù¾Ø³â€ŒØ²Ù…ÛŒÙ†Ù‡ ØµÙØ­Ù‡ Ø§ØµÙ„ÛŒ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯."))
                HomeBackgroundStore.Prune(name);
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø«Ø¨Øª ØªØµÙˆÛŒØ± Ù¾Ø³â€ŒØ²Ù…ÛŒÙ†Ù‡ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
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
            if (await SaveAppearanceAsync("ØªØµÙˆÛŒØ± Ø¯Ù„Ø®ÙˆØ§Ù‡ Ø­Ø°Ù Ø´Ø¯Ø› ØªØµÙˆÛŒØ± Ù¾ÛŒØ´â€ŒÙØ±Ø¶ Ø¨Ø§Ø²Ú¯Ø´Øª."))
                HomeBackgroundStore.Prune(null);
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø­Ø°Ù ØªØµÙˆÛŒØ± Ù¾Ø³â€ŒØ²Ù…ÛŒÙ†Ù‡ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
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
        >= 1024 * 1024 => UiFormat.Number((decimal)bytes / 1024 / 1024) + " Ù…Ú¯Ø§Ø¨Ø§ÛŒØª",
        >= 1024 => UiFormat.Number((decimal)bytes / 1024) + " Ú©ÛŒÙ„ÙˆØ¨Ø§ÛŒØª",
        _ => UiFormat.Number(bytes) + " Ø¨Ø§ÛŒØª"
    };

    private async void SavePin_Click(object sender, RoutedEventArgs e)
    {
        var pin = NewPinBox.Password?.Trim() ?? "";
        var confirm = ConfirmPinBox.Password?.Trim() ?? "";
        if (pin.Length < 4)
        {
            UiMessage.Error("Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ø¨Ø§ÛŒØ¯ Ø­Ø¯Ø§Ù‚Ù„ Û´ Ú©Ø§Ø±Ø§Ú©ØªØ± Ø¨Ø§Ø´Ø¯.");
            return;
        }
        if (!string.Equals(pin, confirm, StringComparison.Ordinal))
        {
            UiMessage.Error("Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ùˆ ØªÚ©Ø±Ø§Ø± Ø¢Ù† ÛŒÚ©Ø³Ø§Ù† Ù†ÛŒØ³Øª.");
            return;
        }

        SavePinButton.IsEnabled = false;
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["security_pin"] = PinHasher.Hash(pin)
                });
            NewPinBox.Clear();
            ConfirmPinBox.Clear();
            PinStatusText.Text = "Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ ÙØ¹Ø§Ù„ Ø´Ø¯Ø› Ø§Ø² Ø§Ø¬Ø±Ø§ÛŒ Ø¨Ø¹Ø¯ÛŒ Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ø®ÙˆØ§Ø³ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.";
            UiMessage.Info("Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.", "Ø§Ù…Ù†ÛŒØª");
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø°Ø®ÛŒØ±Ù‡ Ø±Ù…Ø² Ø¹Ø¨ÙˆØ± Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
        finally
        {
            SavePinButton.IsEnabled = true;
        }
    }

    private async void RemovePin_Click(object sender, RoutedEventArgs e)
    {
        if (!UiMessage.Confirm("Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø­Ø°Ù Ø´ÙˆØ¯ØŸ Ø§Ø² Ø§ÛŒÙ† Ù¾Ø³ Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø¨Ø¯ÙˆÙ† Ø±Ù…Ø² Ø¨Ø§Ø² Ù…ÛŒâ€ŒØ´ÙˆØ¯.")) return;
        try
        {
            await AppServices.Maintenance.SaveSettingsAsync(
                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
                {
                    ["security_pin"] = ""
                });
            NewPinBox.Clear();
            ConfirmPinBox.Clear();
            PinStatusText.Text = "Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ ÙØ¹Ø§Ù„ Ù†ÛŒØ³Øª.";
            UiMessage.Info("Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø­Ø°Ù Ø´Ø¯.", "Ø§Ù…Ù†ÛŒØª");
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø­Ø°Ù Ù‚ÙÙ„ Ø¨Ø±Ù†Ø§Ù…Ù‡ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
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
            Title = "Ø§Ù†ØªØ®Ø§Ø¨ Ù„ÙˆÚ¯ÙˆÛŒ Ú©Ø³Ø¨â€ŒÙˆÚ©Ø§Ø±",
            Filter = "ØªØµØ§ÙˆÛŒØ± (*.png;*.jpg;*.jpeg;*.bmp;*.gif)|*.png;*.jpg;*.jpeg;*.bmp;*.gif|Ù‡Ù…Ù‡ ÙØ§ÛŒÙ„â€ŒÙ‡Ø§ (*.*)|*.*",
            CheckFileExists = true
        };
        if (dialog.ShowDialog() != true) return;

        if (!BrandingStore.CanDecode(dialog.FileName))
        {
            UiMessage.Error("ÙØ§ÛŒÙ„ Ø§Ù†ØªØ®Ø§Ø¨â€ŒØ´Ø¯Ù‡ ÛŒÚ© ØªØµÙˆÛŒØ± Ù…Ø¹ØªØ¨Ø± Ù†ÛŒØ³Øª.");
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
            CompanySaveHint.Text = "Ù„ÙˆÚ¯Ùˆ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯ Ùˆ Ø¯Ø± ÙØ§Ú©ØªÙˆØ± Ú†Ø§Ù¾ÛŒ Ù†Ù…Ø§ÛŒØ´ Ø¯Ø§Ø¯Ù‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.";
        }
        catch (Exception ex)
        {
            CompanySaveHint.Text = string.Empty;
            UiMessage.Error("Ø«Ø¨Øª Ù„ÙˆÚ¯Ùˆ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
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
            CompanySaveHint.Text = "Ù„ÙˆÚ¯Ùˆ Ø­Ø°Ù Ø´Ø¯.";
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø­Ø°Ù Ù„ÙˆÚ¯Ùˆ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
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
            FiscalLockStatusText.Text = "Ù‚ÙÙ„ ØªØ§ " + UiFormat.Date(date);
            FiscalLockHint.Text = "Ø«Ø¨ØªØŒ ÙˆÛŒØ±Ø§ÛŒØ´ Ùˆ Ø­Ø°Ù Ø§Ø³Ù†Ø§Ø¯ Ùˆ ÙØ§Ú©ØªÙˆØ±Ù‡Ø§ Ø¨Ø§ ØªØ§Ø±ÛŒØ® Ù…Ø³Ø§ÙˆÛŒ ÛŒØ§ Ù‚Ø¨Ù„ Ø§Ø² "
                                  + UiFormat.Date(date) + " Ù…Ø³Ø¯ÙˆØ¯ Ø§Ø³Øª. Ø¨Ø±Ø§ÛŒ ØªØºÛŒÛŒØ±ØŒ ØªØ§Ø±ÛŒØ® Ø¬Ø¯ÛŒØ¯ Ø±Ø§ Ø§Ø¹Ù…Ø§Ù„ Ú©Ù†ÛŒØ¯.";
            ClearFiscalLockButton.IsEnabled = true;
        }
        else
        {
            FiscalLockStatusText.Text = "Ù‚ÙÙ„ ØºÛŒØ±ÙØ¹Ø§Ù„";
            FiscalLockHint.Text = "Ø¨Ø±Ø§ÛŒ ÙØ¹Ø§Ù„â€ŒØ³Ø§Ø²ÛŒØŒ ØªØ§Ø±ÛŒØ® Ù¾Ø§ÛŒØ§Ù† Ø¯ÙˆØ±Ù‡ Ø¨Ø³ØªÙ‡â€ŒØ´Ø¯Ù‡ Ø±Ø§ Ø§Ù†ØªØ®Ø§Ø¨ Ùˆ Â«Ø§Ø¹Ù…Ø§Ù„ Ù‚ÙÙ„Â» Ø±Ø§ Ø¨Ø²Ù†ÛŒØ¯.";
            ClearFiscalLockButton.IsEnabled = false;
        }
    }

    private void FiscalLockDate_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (FiscalLockDatePicker.SelectedDate is { } date)
            FiscalLockHint.Text = "ØªØ§Ø±ÛŒØ® Ø§Ù†ØªØ®Ø§Ø¨ÛŒ: " + UiFormat.Date(date)
                                  + " â€” Ø¨Ø±Ø§ÛŒ Ø§Ø¹Ù…Ø§Ù„ØŒ Ø¯Ú©Ù…Ù‡ Â«Ø§Ø¹Ù…Ø§Ù„ Ù‚ÙÙ„Â» Ø±Ø§ Ø¨Ø²Ù†ÛŒØ¯.";
    }

    private async void SaveFiscalLock_Click(object sender, RoutedEventArgs e)
    {
        if (FiscalLockDatePicker.SelectedDate is not { } date)
        {
            UiMessage.Error("Ø§Ø¨ØªØ¯Ø§ ØªØ§Ø±ÛŒØ® Ù‚ÙÙ„ Ø±Ø§ Ø§Ù†ØªØ®Ø§Ø¨ Ú©Ù†ÛŒØ¯.");
            return;
        }

        if (!UiMessage.Confirm(
                $"Ø§Ø² Ø§ÛŒÙ† Ù¾Ø³ Ø«Ø¨ØªØŒ ÙˆÛŒØ±Ø§ÛŒØ´ Ùˆ Ø­Ø°Ù Ø§Ø³Ù†Ø§Ø¯ Ø¨Ø§ ØªØ§Ø±ÛŒØ® {UiFormat.Date(date)} ÛŒØ§ Ù‚Ø¨Ù„ Ø§Ø² Ø¢Ù† Ù…Ù…Ú©Ù† Ù†ÛŒØ³Øª.\n\nØ§Ø¹Ù…Ø§Ù„ Ø´ÙˆØ¯ØŸ",
                "Ù‚ÙÙ„ Ø¯ÙˆØ±Ù‡ Ù…Ø§Ù„ÛŒ"))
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
            FiscalLockHint.Text = "Ù‚ÙÙ„ Ø¯ÙˆØ±Ù‡ Ù…Ø§Ù„ÛŒ Ø§Ø¹Ù…Ø§Ù„ Ø´Ø¯.";
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø§Ø¹Ù…Ø§Ù„ Ù‚ÙÙ„ Ø¯ÙˆØ±Ù‡ Ù…Ø§Ù„ÛŒ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
        finally
        {
            SaveFiscalLockButton.IsEnabled = true;
        }
    }

    private async void ClearFiscalLock_Click(object sender, RoutedEventArgs e)
    {
        if (_fiscalLock is null) return;
        if (!UiMessage.Confirm("Ù‚ÙÙ„ Ø¯ÙˆØ±Ù‡ Ù…Ø§Ù„ÛŒ Ø¨Ø±Ø¯Ø§Ø´ØªÙ‡ Ø´ÙˆØ¯ØŸ Ù¾Ø³ Ø§Ø² Ø¢Ù† ÙˆÛŒØ±Ø§ÛŒØ´ Ø§Ø³Ù†Ø§Ø¯ Ù‚Ø¯ÛŒÙ…ÛŒ Ù…Ø¬Ø§Ø² Ù…ÛŒâ€ŒØ´ÙˆØ¯.", "Ù‚ÙÙ„ Ø¯ÙˆØ±Ù‡ Ù…Ø§Ù„ÛŒ"))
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
            FiscalLockHint.Text = "Ù‚ÙÙ„ Ø¯ÙˆØ±Ù‡ Ù…Ø§Ù„ÛŒ Ø¨Ø±Ø¯Ø§Ø´ØªÙ‡ Ø´Ø¯.";
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø¨Ø±Ø¯Ø§Ø´ØªÙ† Ù‚ÙÙ„ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
        finally
        {
            ClearFiscalLockButton.IsEnabled = _fiscalLock is not null;
        }
    }

    private async void SaveCompany_Click(object sender, RoutedEventArgs e)
    {
        SaveCompanyButton.IsEnabled = false;
        CompanySaveHint.Text = "Ø¯Ø± Ø­Ø§Ù„ Ø°Ø®ÛŒØ±Ù‡...";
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
            CompanySaveHint.Text = "Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.";
            if (System.Windows.Application.Current.MainWindow is MainWindow main)
                main.ApplyBusinessIdentity(CompanyNameBox.Text);
        }
        catch (Exception ex)
        {
            CompanySaveHint.Text = string.Empty;
            UiMessage.Error("Ø°Ø®ÛŒØ±Ù‡ Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ú©Ø³Ø¨â€ŒÙˆÚ©Ø§Ø± Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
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
            UiMessage.Info("Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¨Ø§ Ù…ÙˆÙÙ‚ÛŒØª Ø§ÛŒØ¬Ø§Ø¯ Ø´Ø¯:\n" + path, "Ù¾Ø´ØªÛŒØ¨Ø§Ù†â€ŒÚ¯ÛŒØ±ÛŒ");
            IsEnabled = true;
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("Ø§ÛŒØ¬Ø§Ø¯ Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
    }

    private async void ExportBackup_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new SaveFileDialog
        {
            Title = "Ø°Ø®ÛŒØ±Ù‡ Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¯Ø± Ù…Ø­Ù„ Ø¯Ù„Ø®ÙˆØ§Ù‡",
            Filter = "ÙØ§ÛŒÙ„ Ù¾Ø§ÛŒÚ¯Ø§Ù‡ Ø¯Ø§Ø¯Ù‡ (*.db)|*.db|Ù‡Ù…Ù‡ ÙØ§ÛŒÙ„â€ŒÙ‡Ø§ (*.*)|*.*",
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
            UiMessage.Info("Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¨Ø§ Ù…ÙˆÙÙ‚ÛŒØª Ø¯Ø± Ù…Ø³ÛŒØ± Ø§Ù†ØªØ®Ø§Ø¨â€ŒØ´Ø¯Ù‡ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯:\n" + dialog.FileName, "Ù¾Ø´ØªÛŒØ¨Ø§Ù†â€ŒÚ¯ÛŒØ±ÛŒ");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("Ø°Ø®ÛŒØ±Ù‡ Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¯Ø± Ù…Ø­Ù„ Ø¯Ù„Ø®ÙˆØ§Ù‡ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
    }

    private async void RestoreFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Ø§Ù†ØªØ®Ø§Ø¨ ÙØ§ÛŒÙ„ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¨Ø±Ø§ÛŒ Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ",
            Filter = "ÙØ§ÛŒÙ„ Ù¾Ø§ÛŒÚ¯Ø§Ù‡ Ø¯Ø§Ø¯Ù‡ (*.db;*.sqlite;*.bak)|*.db;*.sqlite;*.bak|Ù‡Ù…Ù‡ ÙØ§ÛŒÙ„â€ŒÙ‡Ø§ (*.*)|*.*",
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
            UiMessage.Error("ÙØ§ÛŒÙ„ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ù¾ÛŒØ¯Ø§ Ù†Ø´Ø¯.");
            return;
        }
        if (!UiMessage.Confirm(
                "Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ÛŒ ÙØ¹Ù„ÛŒ Ø¨Ø§ Ù…Ø­ØªÙˆØ§ÛŒ Ø§ÛŒÙ† ÙØ§ÛŒÙ„ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¬Ø§ÛŒÚ¯Ø²ÛŒÙ† Ù…ÛŒâ€ŒØ´ÙˆÙ†Ø¯:\n" + Path.GetFileName(path) +
                "\n\nÙ¾ÛŒØ´ Ø§Ø² Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒØŒ Ø¨Ù‡â€ŒØµÙˆØ±Øª Ø®ÙˆØ¯Ú©Ø§Ø± Ø§Ø² Ø¯Ø§Ø¯Ù‡ ÙØ¹Ù„ÛŒ Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø³Ø§Ø®ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯. Ø§Ø¯Ø§Ù…Ù‡ Ù…ÛŒâ€ŒØ¯Ù‡ÛŒØ¯ØŸ",
                "Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ø§Ø·Ù„Ø§Ø¹Ø§Øª")) return;

        IsEnabled = false;
        try
        {
            var result = await AppServices.Maintenance.RestoreAsync(path);
            IsEnabled = true;
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ø§Ù†Ø¬Ø§Ù… Ù†Ø´Ø¯.");
                return;
            }
            UiMessage.Info("Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ø¨Ø§ Ù…ÙˆÙÙ‚ÛŒØª Ø§Ù†Ø¬Ø§Ù… Ø´Ø¯.\n\nÙ†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø®ÙˆØ¯Ú©Ø§Ø± Ø§Ø² Ø¯Ø§Ø¯Ù‡ Ù‚Ø¨Ù„ÛŒ:\n" + result.Value,
                "Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ø§Ø·Ù„Ø§Ø¹Ø§Øª");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
    }

    private async void DeleteBackup_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string path }) return;
        if (!UiMessage.Confirm("Ø§ÛŒÙ† Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¨Ø±Ø§ÛŒ Ù‡Ù…ÛŒØ´Ù‡ Ø­Ø°Ù Ø´ÙˆØ¯ØŸ\n" + Path.GetFileName(path), "Ø­Ø°Ù Ù¾Ø´ØªÛŒØ¨Ø§Ù†"))
            return;
        try
        {
            File.Delete(path);
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø­Ø°Ù Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
    }

    private async void Reset_Click(object sender, RoutedEventArgs e)
    {
        if (!UiMessage.Confirm(
                "Ù‡Ø´Ø¯Ø§Ø±: ØªÙ…Ø§Ù… ÙØ§Ú©ØªÙˆØ±Ù‡Ø§ØŒ Ø§Ø³Ù†Ø§Ø¯ Ø­Ø³Ø§Ø¨Ø¯Ø§Ø±ÛŒØŒ ØªØ±Ø§Ú©Ù†Ø´â€ŒÙ‡Ø§ØŒ Ú†Ú©â€ŒÙ‡Ø§ØŒ Ø§Ù‚Ø³Ø§Ø·ØŒ Ø·Ø±Ùâ€ŒØ­Ø³Ø§Ø¨â€ŒÙ‡Ø§ Ùˆ Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ú©Ø³Ø¨â€ŒÙˆÚ©Ø§Ø± Ù¾Ø§Ú© Ù…ÛŒâ€ŒØ´ÙˆÙ†Ø¯.\n\n" +
                "ÙÙ‚Ø· Ø­Ø³Ø§Ø¨â€ŒÙ‡Ø§ÛŒ Ù¾Ø§ÛŒÙ‡ØŒ Ø¨Ø§Ù†Ú©/ØµÙ†Ø¯ÙˆÙ‚ Ù¾ÛŒØ´â€ŒÙØ±Ø¶ Ùˆ Ú©Ø§Ù„Ø§Ù‡Ø§ÛŒ Ù†Ù…ÙˆÙ†Ù‡ Ø¨Ø§Ø²Ø³Ø§Ø²ÛŒ Ù…ÛŒâ€ŒØ´ÙˆÙ†Ø¯.\n" +
                "Ù¾ÛŒØ´ Ø§Ø² Ø±ÛŒØ³ØªØŒ ÛŒÚ© Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø®ÙˆØ¯Ú©Ø§Ø± Ø³Ø§Ø®ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.\n\nØ§Ø¯Ø§Ù…Ù‡ Ù…ÛŒâ€ŒØ¯Ù‡ÛŒØ¯ØŸ",
                "Ø±ÛŒØ³Øª Ú©Ù„ÛŒ Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§")) return;

        if (!UiMessage.Confirm(
                "Ø§ÛŒÙ† Ø¢Ø®Ø±ÛŒÙ† ØªØ§ÛŒÛŒØ¯ Ø§Ø³Øª.\nØ¢ÛŒØ§ Ø§Ø² Ø±ÛŒØ³Øª Ú©Ø§Ù…Ù„ Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ Ù…Ø·Ù…Ø¦Ù† Ù‡Ø³ØªÛŒØ¯ØŸ",
                "ØªØ§ÛŒÛŒØ¯ Ù†Ù‡Ø§ÛŒÛŒ Ø±ÛŒØ³Øª")) return;

        IsEnabled = false;
        try
        {
            var result = await AppServices.Maintenance.ResetAllAsync();
            IsEnabled = true;
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "Ø±ÛŒØ³Øª Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ Ø§Ù†Ø¬Ø§Ù… Ù†Ø´Ø¯.");
                return;
            }
            CompanySaveHint.Text = string.Empty;
            ThemeManager.SetHomeBackground(null);
            HomeBackgroundStore.Prune(null);
            UiMessage.Info("Ø±ÛŒØ³Øª Ú©Ù„ÛŒ Ø§Ù†Ø¬Ø§Ù… Ø´Ø¯ Ùˆ Ø§Ø·Ù„Ø§Ø¹Ø§Øª Ù¾Ø§ÛŒÙ‡ Ø¨Ø§Ø²Ø³Ø§Ø²ÛŒ Ø´Ø¯Ù†Ø¯.\n\nÙ†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø®ÙˆØ¯Ú©Ø§Ø± Ù‚Ø¨Ù„ Ø§Ø² Ø±ÛŒØ³Øª:\n" + result.Value,
                "Ø±ÛŒØ³Øª Ú©Ù„ÛŒ");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            IsEnabled = true;
            UiMessage.Error("Ø±ÛŒØ³Øª Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
    }

    private async void SaveAutoBackup_Click(object sender, RoutedEventArgs e)
    {
        if (!UiFormat.TryParseInt(RetentionBox.Text, out var retention) || retention < 3 || retention > 500)
        {
            UiMessage.Error("ØªØ¹Ø¯Ø§Ø¯ Ù†Ø³Ø®Ù‡â€ŒÙ‡Ø§ÛŒ Ù†Ú¯Ù‡Ø¯Ø§Ø±ÛŒâ€ŒØ´Ø¯Ù‡ Ø¨Ø§ÛŒØ¯ Ø¹Ø¯Ø¯ÛŒ Ø¨ÛŒÙ† Û³ Ùˆ ÛµÛ°Û° Ø¨Ø§Ø´Ø¯.");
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
                ? $"ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯ Ùˆ {UiFormat.Number(pruned)} Ù†Ø³Ø®Ù‡ Ù‚Ø¯ÛŒÙ…ÛŒ Ù¾Ø§Ú©â€ŒØ³Ø§Ø²ÛŒ Ø´Ø¯."
                : "ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø®ÙˆØ¯Ú©Ø§Ø± Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.";
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø°Ø®ÛŒØ±Ù‡ ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø®ÙˆØ¯Ú©Ø§Ø± Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
        finally
        {
            SaveAutoBackupButton.IsEnabled = true;
        }
    }

    private async void CheckIntegrity_Click(object sender, RoutedEventArgs e)
    {
        CheckIntegrityButton.IsEnabled = false;
        IntegrityText.Text = "Ø¯Ø± Ø­Ø§Ù„ Ø¨Ø±Ø±Ø³ÛŒ...";
        try
        {
            var result = await AppServices.Maintenance.CheckIntegrityAsync();
            SetIntegrityState(result.Success, result.Error ?? "ok");
            if (result.Success)
                UiMessage.Info("Ù¾Ø§ÛŒÚ¯Ø§Ù‡ Ø¯Ø§Ø¯Ù‡ Ø³Ø§Ù„Ù… Ø§Ø³Øª Ùˆ Ù‡ÛŒÚ† Ø®Ø·Ø§ÛŒÛŒ Ù¾ÛŒØ¯Ø§ Ù†Ø´Ø¯.", "Ø¨Ø±Ø±Ø³ÛŒ Ø³Ù„Ø§Ù…Øª");
            else
                UiMessage.Error("Ø¨Ø±Ø±Ø³ÛŒ Ø³Ù„Ø§Ù…Øª Ù¾Ø§ÛŒÚ¯Ø§Ù‡ Ø¯Ø§Ø¯Ù‡ Ù…Ø´Ú©Ù„ Ù¾ÛŒØ¯Ø§ Ú©Ø±Ø¯:\n" + (result.Error ?? "Ù†Ø§Ù…Ø´Ø®Øµ"));
        }
        catch (Exception ex)
        {
            SetIntegrityState(false, ex.Message);
            UiMessage.Error("Ø¨Ø±Ø±Ø³ÛŒ Ø³Ù„Ø§Ù…Øª Ù¾Ø§ÛŒÚ¯Ø§Ù‡ Ø¯Ø§Ø¯Ù‡ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯:\n" + ex.Message);
        }
        finally
        {
            CheckIntegrityButton.IsEnabled = true;
        }
    }

    private void SetIntegrityState(bool ok, string message)
    {
        if (IntegrityText is null) return;
        IntegrityText.Text = ok ? "Ø³Ø§Ù„Ù…" : "Ù…Ø´Ú©Ù„";
        IntegrityText.Foreground = (System.Windows.Media.Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
        if (IntegrityDot is not null)
            IntegrityDot.Fill = (System.Windows.Media.Brush)FindResource(ok ? "SuccessBrush" : "DangerBrush");
        IntegrityText.ToolTip = ok ? "Ø³Ù„Ø§Ù…Øª Ù¾Ø§ÛŒÚ¯Ø§Ù‡ Ø¯Ø§Ø¯Ù‡ ØªØ§ÛŒÛŒØ¯ Ø´Ø¯." : message;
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
            UiMessage.Error("Ø¨Ø§Ø²Ú©Ø±Ø¯Ù† Ù¾ÙˆØ´Ù‡ Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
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
                UiMessage.Error(result.Error ?? "Ø°Ø®ÛŒØ±Ù‡ ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ù‡Ù…Ú¯Ø§Ù…â€ŒØ³Ø§Ø²ÛŒ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯.");
                return false;
            }

            SyncTokenBox.Clear();
            SyncPasswordBox.Clear();
            var sync = await AppServices.Sync.GetSettingsAsync();
            await UpdateSyncStatusAsync(sync);
            if (showSuccess)
                UiMessage.Info("ØªÙ†Ø¸ÛŒÙ…Ø§Øª Ù‡Ù…Ú¯Ø§Ù…â€ŒØ³Ø§Ø²ÛŒ Ø¨Ø§ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ø°Ø®ÛŒØ±Ù‡ Ø´Ø¯.");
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
            parts.Add("Ù‡Ù…Ú¯Ø§Ù…â€ŒØ³Ø§Ø²ÛŒ ØºÛŒØ±ÙØ¹Ø§Ù„ Ø§Ø³Øª.");
        else if (!sync.IsConfigured)
            parts.Add("Ø¨Ø±Ø§ÛŒ ÙØ¹Ø§Ù„â€ŒØ³Ø§Ø²ÛŒØŒ ØªÙˆÚ©Ù† Ùˆ Ø±Ù…Ø² Ø±Ù…Ø²Ù†Ú¯Ø§Ø±ÛŒ Ø±Ø§ Ú©Ø§Ù…Ù„ Ú©Ù†ÛŒØ¯.");
        else
            parts.Add($"Ù…ØªØµÙ„ Ø¨Ù‡ {sync.Owner}/{sync.Repository} Â· Ø´Ø§Ø®Ù‡ {sync.Branch}");

        parts.Add(status.LastSyncText);
        if (!string.IsNullOrWhiteSpace(status.CommitText)) parts.Add(status.CommitText);
        if (!string.IsNullOrWhiteSpace(status.LastError)) parts.Add("Ø¢Ø®Ø±ÛŒÙ† Ø®Ø·Ø§: " + status.LastError);
        SyncStatusText.Text = Dakhl.Domain.FaText.Digits(string.Join("  Â·  ", parts));
    }

    private async void SaveSync_Click(object sender, RoutedEventArgs e) => await SaveSyncAsync(true);

    private async void TestSync_Click(object sender, RoutedEventArgs e)
    {
        TestSyncButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Sync.TestConnectionAsync(ReadSyncSettings());
            if (result.Success)
                UiMessage.Info("Ø§ØªØµØ§Ù„ Ø¨Ù‡ Ù…Ø®Ø²Ù† Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ø¨Ø±Ù‚Ø±Ø§Ø± Ø§Ø³Øª.");
            else
                UiMessage.Error(result.Error ?? "Ø¢Ø²Ù…Ø§ÛŒØ´ Ø§ØªØµØ§Ù„ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯.");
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
                UiMessage.Info(result.Value ?? "Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø¨Ù‡ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ø§Ø±Ø³Ø§Ù„ Ø´Ø¯.");
                await RefreshAsync();
            }
            else
            {
                UiMessage.Error(result.Error ?? "Ø§Ø±Ø³Ø§Ù„ Ø¨Ù‡ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯.");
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
            "Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ÛŒ ÙØ¹Ù„ÛŒ Ø¨Ø§ Ø¢Ø®Ø±ÛŒÙ† Ù†Ø³Ø®Ù‡ Ù…ÙˆØ¬ÙˆØ¯ Ø±ÙˆÛŒ Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ø¬Ø§ÛŒÚ¯Ø²ÛŒÙ† Ù…ÛŒâ€ŒØ´ÙˆØ¯.\n" +
            "Ù¾ÛŒØ´ Ø§Ø² Ø¬Ø§ÛŒÚ¯Ø²ÛŒÙ†ÛŒØŒ Ø¨Ù‡â€ŒØµÙˆØ±Øª Ø®ÙˆØ¯Ú©Ø§Ø± Ø§Ø² Ø¯Ø§Ø¯Ù‡ ÙØ¹Ù„ÛŒ Ù†Ø³Ø®Ù‡ Ù¾Ø´ØªÛŒØ¨Ø§Ù† Ø³Ø§Ø®ØªÙ‡ Ù…ÛŒâ€ŒØ´ÙˆØ¯.\n\n" +
            "Ø§Ø¯Ø§Ù…Ù‡ Ù…ÛŒâ€ŒØ¯Ù‡ÛŒØ¯ØŸ",
            "Ø¯Ø±ÛŒØ§ÙØª Ø§Ø² Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨", MessageBoxButton.YesNo, MessageBoxImage.Question,
            MessageBoxResult.No, MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign);
        if (answer != MessageBoxResult.Yes) return;

        if (!await SaveSyncAsync(false)) return;
        SyncPullButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Sync.PullAsync(force: true);
            if (result.Success)
            {
                UiMessage.Info((result.Value ?? "Ø¯Ø§Ø¯Ù‡â€ŒÙ‡Ø§ Ø¨Ø§Ø²ÛŒØ§Ø¨ÛŒ Ø´Ø¯.") +
                               "\nØ¨Ø±Ø§ÛŒ Ø¨Ù‡â€ŒØ±ÙˆØ² Ø´Ø¯Ù† Ù‡Ù…Ù‡ ØµÙØ­Ù‡â€ŒÙ‡Ø§ØŒ Ø¨Ø±Ù†Ø§Ù…Ù‡ Ø±Ø§ ÛŒÚ©â€ŒØ¨Ø§Ø± Ø¨Ø¨Ù†Ø¯ÛŒØ¯ Ùˆ Ø¯ÙˆØ¨Ø§Ø±Ù‡ Ø¨Ø§Ø² Ú©Ù†ÛŒØ¯.");
                await RefreshAsync();
            }
            else
            {
                UiMessage.Error(result.Error ?? "Ø¯Ø±ÛŒØ§ÙØª Ø§Ø² Ú¯ÛŒØªâ€ŒÙ‡Ø§Ø¨ Ù†Ø§Ù…ÙˆÙÙ‚ Ø¨ÙˆØ¯.");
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
