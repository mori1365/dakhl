using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class BankPickerWindow : Window
{
    private readonly string? _preselectedCode;

    public BankPickerWindow(string? preselectedCode = null)
    {
        InitializeComponent();
        _preselectedCode = preselectedCode;
        BankList.ItemsSource = BankCatalog.All;
        ResultCountText.Text = $"{UiFormat.Number(BankCatalog.All.Count)} بانک";
        Loaded += (_, _) =>
        {
            if (!string.IsNullOrWhiteSpace(_preselectedCode) &&
                BankCatalog.Find(_preselectedCode) is { } match)
            {
                BankList.SelectedItem = match;
                BankList.ScrollIntoView(match);
            }
            SearchBox.Focus();
        };
    }

    public BankInfo? SelectedBank { get; private set; }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        var query = BankCatalog.Normalize(SearchBox.Text);
        var items = query.Length == 0
            ? BankCatalog.All
            : BankCatalog.All
                .Where(b => b.NormalizedName.Contains(query, StringComparison.Ordinal) ||
                            b.NormalizedAliases.Any(a => a.Contains(query, StringComparison.Ordinal)))
                .ToList();

        BankList.ItemsSource = items;
        ResultCountText.Text = $"{UiFormat.Number(items.Count)} بانک";
        EmptyPanel.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void BankList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        SelectedBank = BankList.SelectedItem as BankInfo;
        AcceptButton.IsEnabled = SelectedBank is not null;
        SelectedBankText.Text = FaText.Digits(SelectedBank?.Name ?? "بانکی انتخاب نشده است");
    }

    private void BankList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (SelectedBank is not null) DialogResult = true;
    }

    private void Accept_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedBank is null)
        {
            UiMessage.Error("یک بانک را از فهرست انتخاب کنید.");
            return;
        }
        DialogResult = true;
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.Enter && SelectedBank is not null) DialogResult = true;
    }
}
