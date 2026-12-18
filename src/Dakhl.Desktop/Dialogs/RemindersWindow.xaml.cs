using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class RemindersWindow : Window
{
    private readonly ReminderSummary _summary;

    public string? NavigationKey { get; private set; }

    public RemindersWindow(ReminderSummary summary)
    {
        InitializeComponent();
        _summary = summary;
        HeadlineText.Text = summary.TotalCount == 0
            ? Dakhl.Domain.FaText.Digits(summary.Headline)
            : Dakhl.Domain.FaText.Digits(summary.Headline + "  Â·  Ø¬Ù…Ø¹ " + Dakhl.Domain.FaText.Number(summary.TotalAmount) + " Ø±ÛŒØ§Ù„");
        ItemsList.ItemsSource = summary.Items;
        EmptyPanel.Visibility = summary.TotalCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        ItemsList.Visibility = summary.TotalCount == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ItemsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void OpenSelected()
    {
        if (ItemsList.SelectedItem is not ReminderItem item) return;
        NavigationKey = item.Kind == "cheque" ? "cheques" : "installments";
        DialogResult = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            OpenSelected();
            e.Handled = true;
        }
    }
}
