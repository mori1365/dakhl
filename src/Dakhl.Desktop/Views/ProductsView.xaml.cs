using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Microsoft.Win32;

namespace Dakhl.Desktop.Views;

public partial class ProductsView : UserControl, IRefreshablePage
{
    private List<Product> _all = new();

    public ProductsView()
    {
        InitializeComponent();
    }

    public async Task RefreshAsync()
    {
        _all = await AppServices.Products.GetAllAsync(null, true);
        TotalCountText.Text = UiFormat.Number(_all.Count(x => x.IsActive));
        GoodsCountText.Text = UiFormat.Number(_all.Count(x => x.IsActive && !x.IsService));
        ServicesCountText.Text = UiFormat.Number(_all.Count(x => x.IsActive && x.IsService));
        InactiveCountText.Text = UiFormat.Number(_all.Count(x => !x.IsActive));
        ApplyFilter();
    }

    private void ApplyFilter()
    {
        if (ProductsGrid is null || EmptyPanel is null) return;

        var search = FaText.NormalizeDigits(Search.Text?.Trim() ?? "");
        var mode = TypeFilter.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : "all";

        IEnumerable<Product> filtered = mode switch
        {
            "goods" => _all.Where(x => x.IsActive && !x.IsService),
            "services" => _all.Where(x => x.IsActive && x.IsService),
            "inactive" => _all.Where(x => !x.IsActive),
            "everything" => _all,
            _ => _all.Where(x => x.IsActive)
        };

        filtered = filtered.Where(x => search.Length == 0
            || x.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
            || x.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
            || (x.Category?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
            || (x.Barcode?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
            || (x.Unit?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false));

        var list = filtered.OrderByDescending(x => x.IsActive).ThenBy(x => x.Code).ToList();
        ProductsGrid.ItemsSource = list;
        EmptyPanel.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        var dialog = new ProductEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        if (sender is not Button { Tag: int id }) return;
        var dialog = new ProductEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        if (sender is not Button { Tag: int id }) return;
        var product = _all.FirstOrDefault(x => x.Id == id);
        if (product is null || !UiMessage.Confirm($"کالا/خدمت «{product.Name}» حذف شود؟")) return;
        var result = await AppServices.Products.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف کالا انجام نشد.");
            return;
        }
        UiMessage.Info("کالا/خدمت حذف شد.");
        await RefreshAsync();
    }

    private async void Import_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        var dialog = new OpenFileDialog
        {
            Filter = "فایل CSV (*.csv)|*.csv",
            Title = "ورود گروهی کالاها و خدمات"
        };
        if (dialog.ShowDialog() != true) return;

        try
        {
            var (headers, rows) = CsvImport.Read(dialog.FileName);
            if (rows.Count == 0)
            {
                UiMessage.Info("فایل انتخاب‌شده ردیف داده‌ای ندارد.");
                return;
            }

            var nameIndex = CsvImport.IndexOf(headers, "name", "نام");
            if (nameIndex < 0)
            {
                UiMessage.Error("ستون «name» (نام کالا) در فایل یافت نشد.");
                return;
            }

            var codeIndex = CsvImport.IndexOf(headers, "code", "کد");
            var unitIndex = CsvImport.IndexOf(headers, "unit", "واحد");
            var categoryIndex = CsvImport.IndexOf(headers, "category", "دسته");
            var barcodeIndex = CsvImport.IndexOf(headers, "barcode", "بارکد");
            var saleIndex = CsvImport.IndexOf(headers, "sale_price", "sale", "قیمت فروش");
            var purchaseIndex = CsvImport.IndexOf(headers, "purchase_price", "purchase", "قیمت خرید");
            var taxIndex = CsvImport.IndexOf(headers, "tax_rate", "tax", "مالیات");
            var serviceIndex = CsvImport.IndexOf(headers, "is_service", "service", "خدمت");
            var activeIndex = CsvImport.IndexOf(headers, "is_active", "active", "فعال");
            var notesIndex = CsvImport.IndexOf(headers, "notes", "توضیحات");

            var saved = 0;
            var failed = 0;
            var firstError = "";
            foreach (var row in rows)
            {
                var name = CsvImport.Text(row, nameIndex);
                if (string.IsNullOrWhiteSpace(name))
                {
                    failed++;
                    continue;
                }

                var code = CsvImport.Text(row, codeIndex);
                if (string.IsNullOrWhiteSpace(code)) code = await AppServices.Products.GetNextCodeAsync();

                var serviceText = CsvImport.Text(row, serviceIndex).ToLowerInvariant();
                var product = new Product
                {
                    Code = code,
                    Name = name,
                    Unit = CsvImport.Text(row, unitIndex),
                    Category = CsvImport.Text(row, categoryIndex),
                    Barcode = CsvImport.Text(row, barcodeIndex),
                    SalePrice = CsvImport.Amount(row, saleIndex),
                    PurchasePrice = CsvImport.Amount(row, purchaseIndex),
                    TaxRate = CsvImport.Amount(row, taxIndex),
                    IsService = CsvImport.Bool(row, serviceIndex, false) || serviceText.Contains("خدمت"),
                    IsActive = CsvImport.Bool(row, activeIndex, true),
                    Notes = CsvImport.Text(row, notesIndex)
                };

                var result = await AppServices.Products.SaveAsync(product);
                if (result.Success) saved++;
                else
                {
                    failed++;
                    if (firstError.Length == 0) firstError = $"{name}: {result.Error}";
                }
            }

            await RefreshAsync();
            var message = $"{UiFormat.Number(saved)} ردیف با موفقیت وارد شد.";
            if (failed > 0) message += $"\n{UiFormat.Number(failed)} ردیف وارد نشد." + (firstError.Length > 0 ? "\nنمونه خطا: " + firstError : "");
            UiMessage.Info(message, "ورود CSV");
        }
        catch (Exception ex)
        {
            UiMessage.Error("خواندن فایل CSV ناموفق بود:\n" + ex.Message);
        }
    }

    private void Statement_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new ProductStatementWindow(id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Barcode_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var product = _all.FirstOrDefault(x => x.Id == id);
        if (product is not null) await PrintBarcodeAsync(product);
    }

    private async void ContextBarcode_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProduct is not { } product) return;
        await PrintBarcodeAsync(product);
    }

    private async Task PrintBarcodeAsync(Product product)
    {
        try
        {
            var settings = await AppServices.Maintenance.GetSettingsAsync();
            var doc = ReportDocumentBuilder.BarcodeLabels(product, 12,
                companyName: settings.GetValueOrDefault("company_name"));
            new PrintPreviewWindow(doc, FaText.Digits("برچسب بارکد " + product.Name)) { Owner = Window.GetWindow(this) }.ShowDialog();
        }
        catch (Exception ex)
        {
            UiMessage.Error("ساخت برچسب بارکد ناموفق بود:\n" + ex.Message);
        }
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        if (sender is not Button { Tag: int id }) return;
        var product = _all.FirstOrDefault(x => x.Id == id);
        if (product is null) return;

        var result = await AppServices.Products.SetActiveAsync(id, !product.IsActive);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "تغییر وضعیت کالا انجام نشد.");
            return;
        }
        await RefreshAsync();
    }

    private async void ProductsGrid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (ProductsGrid.SelectedItem is not Product product) return;
        var dialog = new ProductEditorWindow(product.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    private Product? SelectedProduct => ProductsGrid.SelectedItem as Product;
    private async void ContextEdit_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        if (SelectedProduct is not { } p) return;
        var dialog = new ProductEditorWindow(p.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
    private void ContextStatement_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProduct is not { } p) return;
        new ProductStatementWindow(p.Id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }
    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (!AccessControl.Require(Permission.ManageProducts)) return;
        if (SelectedProduct is not { } p) return;
        if (!UiMessage.Confirm($"کالای «{p.Name}» حذف شود؟")) return;
        var result = await AppServices.Products.DeleteAsync(p.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف ناموفق بود."); return; }
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
}