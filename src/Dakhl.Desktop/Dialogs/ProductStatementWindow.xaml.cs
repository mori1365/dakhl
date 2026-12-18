using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class ProductStatementWindow : Window
{
    private readonly int _productId;
    private string _productName = string.Empty;
    private List<ProductStatementRow> _rows = new();

    public ProductStatementWindow(int productId)
    {
        InitializeComponent();
        _productId = productId;
        var today = DateTime.Today;
        ToPicker.SelectedDate = today;
        FromPicker.SelectedDate = StartOfPersianYear(today);
        Loaded += async (_, _) => await LoadProductAsync();
    }

    private async Task LoadProductAsync()
    {
        var product = await AppServices.Products.GetByIdAsync(_productId);
        if (product is null)
        {
            UiMessage.Error("کالا یا خدمت مورد نظر یافت نشد.");
            Close();
            return;
        }

        _productName = product.Name;
        HeaderTitle.Text = FaText.Digits("صورت‌حساب " + product.Name);
        HeaderSubtitle.Text = FaText.Digits($"{product.TypeName} · کد {product.Code} · واحد {product.UnitName}");
        await LoadStatementAsync();
    }

    private async Task LoadStatementAsync()
    {
        var from = FromPicker.SelectedDate ?? StartOfPersianYear(DateTime.Today);
        var to = ToPicker.SelectedDate ?? DateTime.Today;
        if (from > to) (from, to) = (to, from);

        try
        {
            _rows = (await AppServices.Products.GetStatementAsync(_productId, from, to))
                .AsEnumerable().Reverse().ToList();
            StatementGrid.ItemsSource = _rows;
            EmptyText.Visibility = _rows.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            var sales = _rows.Where(x => x.InvoiceTypeName is "فروش" or "برگشت از فروش").ToList();
            var purchases = _rows.Where(x => x.InvoiceTypeName is "خرید" or "برگشت از خرید").ToList();
            SalesTotalText.Text = UiFormat.MoneyWithUnit(sales.Sum(x => x.Total));
            PurchaseTotalText.Text = UiFormat.MoneyWithUnit(purchases.Sum(x => x.Total));
            CountText.Text = UiFormat.Number(_rows.Count);
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری صورت‌حساب کالا با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Apply_Click(object sender, RoutedEventArgs e) => await LoadStatementAsync();
    private async void ThisYear_Click(object sender, RoutedEventArgs e)
    {
        FromPicker.SelectedDate = StartOfPersianYear(DateTime.Today);
        ToPicker.SelectedDate = DateTime.Today;
        await LoadStatementAsync();
    }

    private static DateTime StartOfPersianYear(DateTime date)
    {
        var cal = new System.Globalization.PersianCalendar();
        return cal.ToDateTime(cal.GetYear(date), 1, 1, 0, 0, 0, 0);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }
}
