using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class InventoryView : UserControl, IRefreshablePage
{
    private List<Product> _stock = new();
    private List<InventoryMovement> _movements = new();
    private int? _selectedProductId;

    public InventoryView()
    {
        InitializeComponent();
        var today = DateTime.Today;
        FromPicker.SelectedDate = new DateTime(today.Year, today.Month, 1);
        ToPicker.SelectedDate = today;
    }

    public async Task RefreshAsync()
    {
        try
        {
            await LoadStockAsync();
            await LoadMovementsAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات انبار ناموفق بود:\n" + ex.Message);
        }
    }

    private async Task LoadStockAsync()
    {
        _stock = await AppServices.Inventory.GetStockAsync(null, IncludeZeroCheck.IsChecked == true);
        ApplyStockFilter();
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        StockItemCountText.Text = UiFormat.Number(_stock.Count(x => Math.Abs(x.StockQuantity) > 0.0001m));
        StockValueText.Text = UiFormat.Money(_stock.Sum(x => x.StockValue));
        LowStockCountText.Text = UiFormat.Number(_stock.Count(x => x.IsLowStock && !x.IsOutOfStock));
        OutOfStockCountText.Text = UiFormat.Number(_stock.Count(x => x.IsOutOfStock));
    }

    private void ApplyStockFilter()
    {
        if (StockGrid is null) return;
        var search = StockSearch.Text?.Trim() ?? "";
        var filtered = _stock
            .Where(x => search.Length == 0
                || x.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (x.Category?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false)
                || (x.Barcode?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        StockGrid.ItemsSource = filtered;
        if (StockEmptyPanel is not null)
            StockEmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async Task LoadMovementsAsync()
    {
        _movements = await AppServices.Inventory.GetMovementsAsync(_selectedProductId,
            FromPicker.SelectedDate, ToPicker.SelectedDate);
        ApplyMovementFilter();
    }

    private void ApplyMovementFilter()
    {
        if (MovementGrid is null) return;
        var search = MovementSearch.Text?.Trim() ?? "";
        var filtered = _movements
            .Where(x => search.Length == 0
                || x.ProductName.Contains(search, StringComparison.OrdinalIgnoreCase)
                || x.ProductCode.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (x.Description?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        MovementGrid.ItemsSource = filtered;
        if (MovementEmptyPanel is not null)
            MovementEmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private Product? SelectedStock => StockGrid.SelectedItem as Product;
    private async void ContextAdjust_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedStock is not { } row) return;
        var product = row;
        if (product is null) return;
        var dialog = new InventoryAdjustWindow(row.Id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void StockSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyStockFilter();

    private async void StockFilter_Changed(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        await LoadStockAsync();
    }

    private void MovementSearch_TextChanged(object sender, TextChangedEventArgs e) => ApplyMovementFilter();

    private async void MovementFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        await LoadMovementsAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void Adjust_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new InventoryAdjustWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void RowAdjust_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int productId }) return;
        var dialog = new InventoryAdjustWindow(productId) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void RowMovements_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int productId }) return;
        _selectedProductId = productId;
        Tabs.SelectedIndex = 1;
        await LoadMovementsAsync();
    }

    private async void ClearProductFilter_Click(object sender, RoutedEventArgs e)
    {
        _selectedProductId = null;
        await LoadMovementsAsync();
    }
}
