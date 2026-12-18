using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class GlobalSearchWindow : Window
{
    private static readonly (string Key, string Title, string Subtitle)[] Pages =
    {
        ("dashboard", "داشبورد", "نمای کلی وضعیت مالی"),
        ("invoices", "فاکتورها و فروش", "صدور و پیگیری فاکتور"),
        ("products", "کالاها و خدمات", "کاتالوگ اقلام"),
        ("parties", "اشخاص و طرف‌حساب‌ها", "مشتریان و تامین‌کنندگان"),
        ("cheques", "مدیریت چک‌ها", "چک‌های دریافتی و پرداختی"),
        ("installments", "دفتر اقساط", "طرح‌ها و سررسیدها"),
        ("treasury", "بانک و صندوق", "حساب‌ها و موجودی‌ها"),
        ("transactions", "تراکنش‌های مالی", "دریافت، پرداخت و انتقال"),
        ("accounting", "دفترداری و کدینگ", "اسناد دوبل و دفتر معین"),
        ("reports", "گزارش‌های مالی", "تراز آزمایشی، سود و زیان و ترازنامه"),
        ("settings", "تنظیمات و پشتیبان‌گیری", "اطلاعات کسب‌وکار و داده‌ها")
    };

    private CancellationTokenSource? _cancellation;
    private bool _ready;

    public string? NavigationKey { get; private set; }
    public SearchResult? SelectedRecord { get; private set; }

    public GlobalSearchWindow()
    {
        InitializeComponent();
        Loaded += (_, _) =>
        {
            _ready = true;
            SearchInput.Focus();
            _ = RefreshAsync();
        };
    }

    private async void SearchInput_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (PlaceholderText is not null)
            PlaceholderText.Visibility = string.IsNullOrEmpty(SearchInput.Text)
                ? Visibility.Visible
                : Visibility.Collapsed;
        if (_ready) await RefreshAsync();
    }

    private async Task RefreshAsync()
    {
        _cancellation?.Cancel();
        var cts = new CancellationTokenSource();
        _cancellation = cts;

        var term = SearchInput.Text?.Trim() ?? "";
        try
        {
            if (term.Length > 0)
                await Task.Delay(120, cts.Token);

            var items = new List<SearchResult>();
            foreach (var page in Pages)
            {
                if (term.Length == 0
                    || page.Title.Contains(term, StringComparison.OrdinalIgnoreCase)
                    || page.Subtitle.Contains(term, StringComparison.OrdinalIgnoreCase))
                {
                    items.Add(new SearchResult
                    {
                        Kind = "page",
                        Key = page.Key,
                        Title = page.Title,
                        Subtitle = page.Subtitle,
                        Badge = "صفحه"
                    });
                }
            }

            if (term.Length > 0)
            {
                var records = await AppServices.Search.SearchAsync(term, 8, cts.Token);
                items.AddRange(records);
            }

            if (cts.IsCancellationRequested) return;

            ResultsList.ItemsSource = items;
            EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (items.Count > 0)
            {
                ResultsList.SelectedIndex = 0;
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
            }
        }
        catch (OperationCanceledException)
        {
            // A newer keystroke superseded this search.
        }
        catch (Exception ex)
        {
            EmptyText.Text = FaText.Digits("جستجو ناموفق بود: " + ex.Message);
            EmptyText.Visibility = Visibility.Visible;
        }
    }

    private void OpenSelected()
    {
        if (ResultsList.SelectedItem is not SearchResult item) return;
        if (item.Kind == "page")
            NavigationKey = item.Key;
        else
            SelectedRecord = item;
        DialogResult = true;
    }

    private void ResultsList_MouseDoubleClick(object sender, MouseButtonEventArgs e) => OpenSelected();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                e.Handled = true;
                break;
            case Key.Enter:
                OpenSelected();
                e.Handled = true;
                break;
            case Key.Down when ResultsList.Items.Count > 0:
                ResultsList.SelectedIndex = Math.Min(ResultsList.SelectedIndex + 1, ResultsList.Items.Count - 1);
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
                e.Handled = true;
                break;
            case Key.Up when ResultsList.Items.Count > 0:
                ResultsList.SelectedIndex = Math.Max(ResultsList.SelectedIndex - 1, 0);
                ResultsList.ScrollIntoView(ResultsList.SelectedItem);
                e.Handled = true;
                break;
        }
    }
}
