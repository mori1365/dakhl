using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class WarehouseTransferWindow : Window
{
    private List<Warehouse> _warehouses = new();
    private List<Product> _products = new();
    private bool _loading;

    public WarehouseTransferWindow()
    {
        InitializeComponent();
        DatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _warehouses = await AppServices.Inventory.GetWarehousesAsync();
            FromWarehouseCombo.ItemsSource = _warehouses;
            ToWarehouseCombo.ItemsSource = _warehouses;
            if (_warehouses.Count == 0)
            {
                UiMessage.Error("ابتدا از بخش «انبارها» حداقل یک انبار بسازید.");
                Close();
                return;
            }

            var defaultWarehouse = _warehouses.FirstOrDefault(x => x.IsDefault) ?? _warehouses[0];
            FromWarehouseCombo.SelectedValue = defaultWarehouse.Id;
            ToWarehouseCombo.SelectedValue = _warehouses.FirstOrDefault(x => x.Id != defaultWarehouse.Id)?.Id
                                             ?? defaultWarehouse.Id;
            await LoadProductsAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات انتقال ناموفق بود:\n" + ex.Message);
        }
    }

    private async Task LoadProductsAsync()
    {
        try
        {
            _loading = true;
            var fromId = FromWarehouseCombo.SelectedValue as int? ?? 0;
            var selectedId = ProductCombo.SelectedValue as int? ?? 0;
            _products = fromId > 0
                ? await AppServices.Inventory.GetStockAsync(null, true, false, fromId)
                : new List<Product>();
            ProductCombo.ItemsSource = _products;
            if (selectedId > 0 && _products.Any(x => x.Id == selectedId))
                ProductCombo.SelectedValue = selectedId;
            else if (_products.Count > 0)
                ProductCombo.SelectedIndex = 0;
            else
                CurrentStockText.Text = "موجودی انبار مبدا: —";
            UpdateCurrentStock();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری موجودی انبار ناموفق بود:\n" + ex.Message);
        }
        finally
        {
            _loading = false;
        }
    }

    private async void FromWarehouse_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded || _loading) return;
        await LoadProductsAsync();
    }

    private void Product_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateCurrentStock();

    private void UpdateCurrentStock()
    {
        if (CurrentStockText is null) return;
        var product = ProductCombo.SelectedItem as Product;
        if (product is null)
        {
            CurrentStockText.Text = "موجودی انبار مبدا: —";
            return;
        }
        CurrentStockText.Text = $"موجودی انبار مبدا: {UiFormat.Number(product.StockQuantity)} {product.UnitName}" +
                                $"  ·  میانگین بهای تمام‌شده: {UiFormat.Money(product.AverageCost)}";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProductCombo.SelectedValue is not int productId || productId <= 0)
        {
            UiMessage.Error("کالا را انتخاب کنید.");
            return;
        }
        if (FromWarehouseCombo.SelectedValue is not int fromId || fromId <= 0 ||
            ToWarehouseCombo.SelectedValue is not int toId || toId <= 0)
        {
            UiMessage.Error("انبار مبدا و مقصد را انتخاب کنید.");
            return;
        }
        if (fromId == toId)
        {
            UiMessage.Error("انبار مبدا و مقصد نباید یکی باشند.");
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ انتقال را انتخاب کنید.");
            return;
        }
        var quantity = UiFormat.ParseAmount(QuantityBox.Text);
        if (quantity <= 0)
        {
            UiMessage.Error("تعداد انتقال باید بیشتر از صفر باشد.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var product = ProductCombo.SelectedItem as Product;
            var result = await AppServices.Inventory.TransferAsync(productId, fromId, toId, quantity, date,
                string.IsNullOrWhiteSpace(DescriptionBox.Text) ? null : FaText.NormalizeDigits(DescriptionBox.Text).Trim());
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت انتقال انجام نشد.");
                return;
            }

            await AppServices.Audit.LogAsync("انتقال", "inventory", productId,
                $"انتقال {UiFormat.Number(quantity)} {product?.UnitName ?? ""} از انبار {FromWarehouseCombo.Text} به {ToWarehouseCombo.Text} ثبت شد.");
            UiMessage.Info("انتقال بین انبارها ثبت شد.", "انبار و موجودی");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت انتقال با خطا مواجه شد:\n" + ex.Message);
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
