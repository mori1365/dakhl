using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class JournalViewWindow : Window
{
    private readonly int _id;
    private JournalEntry? _entry;

    public JournalViewWindow(int id)
    {
        InitializeComponent();
        _id = id;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _entry = await AppServices.Journals.GetByIdAsync(_id);
            if (_entry is null)
            {
                UiMessage.Error("سند یافت نشد.");
                Close();
                return;
            }

            TitleText.Text = FaText.Digits("سند " + _entry.Number);
            SubtitleText.Text = FaText.Digits(UiFormat.DateLong(_entry.EntryDate) + " · " + _entry.StatusName);
            StatusText.Text = _entry.StatusName;
            StatusBadge.Background = (System.Windows.Media.Brush)FindResource(_entry.Status switch
            {
                JournalStatus.Posted => "SuccessSoftBrush",
                JournalStatus.Draft => "WarningSoftBrush",
                _ => "DangerSoftBrush"
            });
            StatusText.Foreground = (System.Windows.Media.Brush)FindResource(_entry.Status switch
            {
                JournalStatus.Posted => "SuccessBrush",
                JournalStatus.Draft => "WarningBrush",
                _ => "DangerBrush"
            });
            DescriptionText.Text = string.IsNullOrWhiteSpace(_entry.Description) ? "—" : FaText.Digits(_entry.Description);
            SourceText.Text = _entry.Source switch
            {
                JournalSource.Manual => "دستی",
                JournalSource.Opening => "افتتاحیه",
                JournalSource.Invoice => "فاکتور",
                JournalSource.Transaction => "تراکنش خزانه",
                JournalSource.Cheque => "چک",
                JournalSource.Installment => "قسط",
                JournalSource.Closing => "بستن سال",
                JournalSource.Depreciation => "استهلاک",
                JournalSource.Payroll => "حقوق و دستمزد",
                _ => "سایر"
            };
            TotalText.Text = UiFormat.MoneyWithUnit(_entry.TotalDebit);
            FooterText.Text = _entry.Status == JournalStatus.Posted
                ? "برای برگشت، سند معکوس به‌صورت خودکار ایجاد می‌شود"
                : "این سند قابل برگشت نیست";
            LinesGrid.ItemsSource = _entry.Lines;
            ReverseButton.Visibility = _entry.Status == JournalStatus.Posted ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری سند با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Reverse_Click(object sender, RoutedEventArgs e)
    {
        if (_entry is null) return;
        if (!UiMessage.Confirm("سند برگشت خورده و سند معکوس ایجاد شود؟")) return;
        try
        {
            var result = await AppServices.Journals.ReverseAsync(_entry.Id, DateTime.Today);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "برگشت سند انجام نشد.");
                return;
            }
            UiMessage.Info("سند با موفقیت برگشت خورد.");
            await LoadAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("برگشت سند با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_entry is null) return;
        var window = new PrintPreviewWindow(ReportDocumentBuilder.Journal(_entry), FaText.Digits("سند " + _entry.Number)) { Owner = this };
        window.ShowDialog();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
