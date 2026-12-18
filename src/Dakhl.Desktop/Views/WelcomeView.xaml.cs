using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class WelcomeView : UserControl, IRefreshablePage
{
    public WelcomeView()
    {
        InitializeComponent();
        Loaded += OnLoaded;
        Unloaded += OnUnloaded;
    }

    public async Task RefreshAsync()
    {
        var businessName = "Ø¯Ø®Ù„";
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            if (settings.TryGetValue("company_name", out var name) && !string.IsNullOrWhiteSpace(name))
                businessName = name.Trim();
        }
        catch
        {
            // The welcome page still works when the settings table is unreadable.
        }

        WelcomeBusinessName.Text = Dakhl.Domain.FaText.Digits(businessName);
        BrandName.Text = Dakhl.Domain.FaText.Digits(businessName);

        var now = DateTime.Now;
        WelcomeDateText.Text = UiFormat.DateLong(now);
        GreetingText.Text = now.Hour switch
        {
            < 12 => "ØµØ¨Ø­ Ø¨Ø®ÛŒØ±",
            < 17 => "Ø¸Ù‡Ø± Ø¨Ø®ÛŒØ±",
            < 21 => "Ø¹ØµØ± Ø¨Ø®ÛŒØ±",
            _ => "Ø´Ø¨ Ø¨Ø®ÛŒØ±"
        };

        UpdateBackground();
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        ThemeManager.HomeBackgroundChanged += OnHomeBackgroundChanged;
        UpdateBackground();
        UpdateClip();
        ThemeManager.FadeSlideIn(HeroCard, 10, 260);
    }

    private void OnUnloaded(object sender, RoutedEventArgs e) =>
        ThemeManager.HomeBackgroundChanged -= OnHomeBackgroundChanged;

    private void OnHomeBackgroundChanged() => UpdateBackground();

    private void UpdateBackground()
    {
        var image = HomeBackgroundStore.Load(ThemeManager.HomeBackground, 1920)
                    ?? HomeBackgroundStore.LoadDefault(1920);
        if (image is null)
        {
            PhotoLayer.Background = null;
            PhotoLayer.Opacity = 0;
            ScrimLayer.Opacity = 0;
            return;
        }

        PhotoLayer.Background = new ImageBrush(image)
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center
        };
        PhotoLayer.Opacity = 1;
        ScrimLayer.Opacity = 1;
    }

    private void HeroCard_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateClip();

    private void UpdateClip()
    {
        if (HeroCard.ActualWidth <= 0 || HeroCard.ActualHeight <= 0) return;
        HeroCard.Clip = new RectangleGeometry(
            new Rect(0, 0, HeroCard.ActualWidth, HeroCard.ActualHeight), 22, 22);
    }

    private void NewInvoice_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("invoices");
    private void NewJournal_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("accounting");
    private void Treasury_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("treasury");
    private void Reports_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("reports");
    private void Dashboard_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("dashboard");
    private void Appearance_Click(object sender, RoutedEventArgs e) => AppServices.Navigate("settings");
}
