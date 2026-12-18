using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class RelatedRecordsWindow : Window
{
    private readonly string _kind;
    private readonly int _id;

    public RelatedRecordsWindow(string kind, int id)
    {
        InitializeComponent();
        _kind = kind;
        _id = id;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var result = await AppServices.Related.GetAsync(_kind, _id);
            TitleText.Text = string.IsNullOrWhiteSpace(result.Title) ? "ØµÙˆØ±Øªâ€ŒØ­Ø³Ø§Ø¨ Ù…Ø±ØªØ¨Ø·" : Dakhl.Domain.FaText.Digits(result.Title);
            SubtitleText.Text = Dakhl.Domain.FaText.Digits(result.Subtitle);
            RowsGrid.ItemsSource = result.Rows;
            TotalText.Text = UiFormat.Money(result.TotalAmount);
            CountText.Text = UiFormat.Number(result.Rows.Count);
            EmptyText.Visibility = result.Rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        catch (Exception ex)
        {
            UiMessage.Error("Ø¨Ø§Ø±Ú¯Ø°Ø§Ø±ÛŒ ØµÙˆØ±Øªâ€ŒØ­Ø³Ø§Ø¨ Ù…Ø±ØªØ¨Ø· Ø¨Ø§ Ø®Ø·Ø§ Ù…ÙˆØ§Ø¬Ù‡ Ø´Ø¯:\n" + ex.Message);
        }
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await LoadAsync();

    private void Ledger_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int accountId } || accountId <= 0) return;
        new LedgerWindow(accountId) { Owner = this }.ShowDialog();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
