using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class WarehouseManagerWindow : Window
{
    private List<Warehouse> _warehouses = new();

    public WarehouseManagerWindow()
    {
        InitializeComponent();
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        try
        {
            _warehouses = await AppServices.Inventory.GetWarehousesAsync(includeInactive: true);
            WarehousesGrid.ItemsSource = _warehouses;
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری انبارها با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        var name = FaText.NormalizeDigits(NewNameBox.Text ?? "").Trim();
        if (name.Length == 0)
        {
            UiMessage.Error("نام انبار را وارد کنید.");
            return;
        }

        var result = await AppServices.Inventory.SaveWarehouseAsync(new Warehouse { Name = name, IsActive = true });
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "ثبت انبار انجام نشد.");
            return;
        }
        await AppServices.Audit.LogAsync("ایجاد", "warehouse", result.Value, $"انبار «{name}» ایجاد شد.");
        NewNameBox.Text = "";
        await LoadAsync();
    }

    private async void MakeDefault_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var warehouse = _warehouses.FirstOrDefault(x => x.Id == id);
        if (warehouse is null) return;
        warehouse.IsDefault = true;
        var result = await AppServices.Inventory.SaveWarehouseAsync(warehouse);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "تغییر انبار پیش‌فرض انجام نشد.");
            return;
        }
        await AppServices.Audit.LogAsync("ویرایش", "warehouse", id, $"انبار «{warehouse.Name}» پیش‌فرض شد.");
        await LoadAsync();
    }

    private async void Toggle_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var warehouse = _warehouses.FirstOrDefault(x => x.Id == id);
        if (warehouse is null) return;
        if (warehouse.IsDefault)
        {
            UiMessage.Error("انبار پیش‌فرض را نمی‌توان غیرفعال کرد.");
            return;
        }
        warehouse.IsActive = !warehouse.IsActive;
        var result = await AppServices.Inventory.SaveWarehouseAsync(warehouse);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "تغییر وضعیت انبار انجام نشد.");
            return;
        }
        await LoadAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var warehouse = _warehouses.FirstOrDefault(x => x.Id == id);
        if (warehouse is null) return;
        if (!UiMessage.Confirm($"انبار «{warehouse.Name}» حذف شود؟")) return;
        var result = await AppServices.Inventory.DeleteWarehouseAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف انبار انجام نشد.");
            return;
        }
        await AppServices.Audit.LogAsync("حذف", "warehouse", id, $"انبار «{warehouse.Name}» حذف شد.");
        await LoadAsync();
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ButtonState == MouseButtonState.Pressed) DragMove();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e) { if (e.Key == Key.Escape) Close(); }
}
