using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class InventoryAdjustWindow : Window
{
    private readonly int _initialProductId;
    private List<Product> _products = new();
    private Product? _selected;

    public InventoryAdjustWindow(int productId = 0)
    {
        InitializeComponent();
        _initialProductId = productId;
        DatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _products = await AppServices.Inventory.GetStockAsync(null, true);
            ProductCombo.ItemsSource = _products;
            if (_initialProductId > 0)
                ProductCombo.SelectedValue = _initialProductId;
            else if (_products.Count > 0)
                ProductCombo.SelectedIndex = 0;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری کالاهای انبار ناموفق بود:\n" + ex.Message);
        }
    }

    private void Product_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _selected = _products.FirstOrDefault(x => x.Id == (ProductCombo.SelectedValue as int? ?? 0));
        if (_selected is null)
        {
            CurrentStockText.Text = "—";
            return;
        }

        CurrentStockText.Text = $"{UiFormat.Number(_selected.StockQuantity)} {_selected.UnitName}" +
                                $"  ·  میانگین بهای تمام شده: {UiFormat.Money(_selected.AverageCost)}";
        CountedBox.Text = UiFormat.Number(_selected.StockQuantity, "0.##");
        UpdateDifference();
    }

    private void Counted_Changed(object sender, TextChangedEventArgs e) => UpdateDifference();

    private void UpdateDifference()
    {
        if (DifferenceText is null) return;
        if (_selected is null)
        {
            DifferenceText.Text = "—";
            return;
        }

        var counted = UiFormat.ParseAmount(CountedBox.Text);
        var difference = counted - _selected.StockQuantity;
        var sign = difference > 0 ? "+" : "";
        DifferenceText.Text = $"{sign}{UiFormat.Number(difference)} {_selected.UnitName}";
        var brushKey = difference < 0 ? "DangerBrush" : difference > 0 ? "SuccessBrush" : "MutedBrush";
        DifferenceText.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (ProductCombo.SelectedValue is not int productId || productId <= 0)
        {
            UiMessage.Error("کالا را انتخاب کنید.");
            return;
        }
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ اصلاح را انتخاب کنید.");
            return;
        }

        var counted = UiFormat.ParseAmount(CountedBox.Text);
        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.Inventory.AdjustAsync(productId, counted, date,
                string.IsNullOrWhiteSpace(ReasonBox.Text) ? null : FaText.NormalizeDigits(ReasonBox.Text).Trim());
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت اصلاح موجودی انجام نشد.");
                return;
            }

            await AppServices.Audit.LogAsync("اصلاح", "inventory", productId,
                $"موجودی «{_selected?.Name}» به {UiFormat.Number(counted)} اصلاح شد.");
            UiMessage.Info("اصلاح موجودی ثبت و سند انبار صادر شد.", "انبار و موجودی");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت اصلاح موجودی با خطا مواجه شد:\n" + ex.Message);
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
