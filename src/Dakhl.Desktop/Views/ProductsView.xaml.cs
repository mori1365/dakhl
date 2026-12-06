using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;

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

        var search = Search.Text?.Trim() ?? "";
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
        var dialog = new ProductEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new ProductEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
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

    private void Statement_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        new ProductStatementWindow(id) { Owner = Window.GetWindow(this) }.ShowDialog();
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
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
    private void Filter_Changed(object sender, SelectionChangedEventArgs e) => ApplyFilter();
}