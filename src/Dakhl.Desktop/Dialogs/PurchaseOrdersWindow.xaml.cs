using System.Globalization;
using System.Windows;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class PurchaseOrdersWindow : Window
{
    private readonly List<PurchaseOrderLine> _lines = new();
    private List<PurchaseOrder> _orders = new();

    public PurchaseOrdersWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            var parties = await AppServices.Parties.GetAllAsync();
            PartyCombo.ItemsSource = parties;
            var products = await AppServices.Products.GetAllAsync();
            ProductCombo.ItemsSource = products.Where(p => p.TracksStock).ToList();
            await RefreshOrdersAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری سفارش خرید ناموفق بود:\n" + ex.Message);
        }
    }

    private async Task RefreshOrdersAsync()
    {
        _orders = await AppServices.PurchaseOrders.GetAllAsync();
        OrdersGrid.ItemsSource = null;
        OrdersGrid.ItemsSource = _orders;
        StatusText.Text = $"تعداد سفارش‌ها: {UiFormat.Number(_orders.Count)}";
    }

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        if (ProductCombo.SelectedItem is not Product product)
        {
            UiMessage.Error("کالا را انتخاب کنید.");
            return;
        }
        var qty = UiFormat.ParseAmount(QtyBox.Text);
        var price = UiFormat.ParseAmount(PriceBox.Text);
        if (qty <= 0) { UiMessage.Error("تعداد نامعتبر است."); return; }

        _lines.Add(new PurchaseOrderLine
        {
            ProductId = product.Id,
            ProductName = product.Name,
            Description = product.Name,
            Quantity = qty,
            UnitPrice = price
        });
        LinesGrid.ItemsSource = null;
        LinesGrid.ItemsSource = _lines.ToList();
        QtyBox.Text = "۱";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_lines.Count == 0) { UiMessage.Error("حداقل یک ردیف اضافه کنید."); return; }
        var partyId = PartyCombo.SelectedValue as int?;
        var order = new PurchaseOrder
        {
            OrderDate = DateTime.Today,
            PartyId = partyId,
            Status = PurchaseOrderStatus.Ordered,
            Description = "سفارش خرید",
            Lines = _lines.ToList()
        };
        var result = await AppServices.PurchaseOrders.SaveAsync(order);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "ثبت سفارش ناموفق بود.");
            return;
        }
        _lines.Clear();
        LinesGrid.ItemsSource = null;
        LinesGrid.ItemsSource = _lines;
        UiMessage.Info("سفارش خرید ثبت شد.");
        await RefreshOrdersAsync();
    }

    private async void Receive_Click(object sender, RoutedEventArgs e)
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrder po) { UiMessage.Info("یک سفارش را انتخاب کنید."); return; }
        if (!UiMessage.Confirm($"دریافت سفارش {po.Number} به انبار انجام شود؟")) return;
        var result = await AppServices.PurchaseOrders.ReceiveAsync(po.Id, DateTime.Today);
        if (!result.Success) { UiMessage.Error(result.Error ?? "دریافت ناموفق بود."); return; }
        UiMessage.Info("سفارش به انبار دریافت شد.");
        await RefreshOrdersAsync();
    }

    private async void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (OrdersGrid.SelectedItem is not PurchaseOrder po) { UiMessage.Info("یک سفارش را انتخاب کنید."); return; }
        if (!UiMessage.Confirm($"ابطال سفارش {po.Number}؟")) return;
        var result = await AppServices.PurchaseOrders.CancelAsync(po.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "ابطال ناموفق بود."); return; }
        await RefreshOrdersAsync();
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshOrdersAsync();
    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
    }
}
