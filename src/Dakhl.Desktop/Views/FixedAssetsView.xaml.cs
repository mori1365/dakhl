using System.Windows;
using System.Windows.Controls;
using Dakhl.Application;
using Dakhl.Desktop.Dialogs;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Views;

public partial class FixedAssetsView : UserControl, IRefreshablePage
{
    private List<FixedAsset> _all = new();

    public FixedAssetsView()
    {
        InitializeComponent();
        DepreciationDatePicker.SelectedDate = DateTime.Today;
    }

    public async Task RefreshAsync()
    {
        try
        {
            _all = await AppServices.FixedAssets.GetAllAsync(includeInactive: true);
            CountText.Text = UiFormat.Number(_all.Count(a => a.IsActive));
            CostText.Text = UiFormat.Money(_all.Where(a => a.IsActive).Sum(a => a.Cost));
            DepreciationText.Text = UiFormat.Money(_all.Where(a => a.IsActive).Sum(a => a.AccumulatedDepreciation));
            BookValueText.Text = UiFormat.Money(_all.Where(a => a.IsActive).Sum(a => a.BookValue));
            ApplyFilter();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری دارایی‌ها ناموفق بود:\n" + ex.Message);
        }
    }

    private void ApplyFilter()
    {
        if (AssetsGrid is null || EmptyPanel is null) return;
        var search = Search.Text?.Trim() ?? "";
        var includeInactive = IncludeInactiveCheck.IsChecked == true;
        var filtered = _all
            .Where(a => includeInactive || a.IsActive)
            .Where(a => search.Length == 0
                || a.Code.Contains(search, StringComparison.OrdinalIgnoreCase)
                || a.Name.Contains(search, StringComparison.OrdinalIgnoreCase)
                || (a.Category?.Contains(search, StringComparison.OrdinalIgnoreCase) ?? false))
            .ToList();
        AssetsGrid.ItemsSource = filtered;
        EmptyPanel.Visibility = filtered.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private FixedAsset? SelectedAsset => AssetsGrid.SelectedItem as FixedAsset;
    private async void ContextDelete_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedAsset is not { } asset) return;
        if (!UiMessage.Confirm($"دارایی «{asset.Name}» حذف شود؟")) return;
        var result = await AppServices.FixedAssets.DeleteAsync(asset.Id);
        if (!result.Success) { UiMessage.Error(result.Error ?? "حذف ناموفق بود."); return; }
        UiMessage.Info("دارایی حذف شد.");
        await RefreshAsync();
    }
    private async void ContextRefresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
    private void Search_TextChanged(object sender, TextChangedEventArgs e) => ApplyFilter();
    private void Filter_Changed(object sender, RoutedEventArgs e) => ApplyFilter();

    private async void Refresh_Click(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async void New_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new FixedAssetEditorWindow { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Edit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var dialog = new FixedAssetEditorWindow(id) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Dispose_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var asset = _all.FirstOrDefault(a => a.Id == id);
        if (asset is null) return;
        if (asset.IsDisposed)
        {
            UiMessage.Info("این دارایی قبلاً واگذار شده است.");
            return;
        }
        var dialog = new FixedAssetDisposalWindow(asset) { Owner = Window.GetWindow(this) };
        if (dialog.ShowDialog() == true) await RefreshAsync();
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: int id }) return;
        var asset = _all.FirstOrDefault(a => a.Id == id);
        if (asset is null) return;
        if (!UiMessage.Confirm($"دارایی «{asset.Name}» حذف شود؟")) return;
        var result = await AppServices.FixedAssets.DeleteAsync(id);
        if (!result.Success)
        {
            UiMessage.Error(result.Error ?? "حذف دارایی انجام نشد.");
            return;
        }
        await AppServices.Audit.LogAsync("حذف", "asset", id, $"دارایی ثابت «{asset.Name}» حذف شد.");
        UiMessage.Info("دارایی حذف شد.");
        await RefreshAsync();
    }

    private async void Depreciate_Click(object sender, RoutedEventArgs e)
    {
        if (DepreciationDatePicker.SelectedDate is not DateTime period)
        {
            UiMessage.Error("دوره استهلاک را انتخاب کنید.");
            return;
        }
        if (!UiMessage.Confirm(
                $"استهلاک دارایی‌های فعال برای دوره {UiFormat.Date(period)} ثبت شود؟\n" +
                "این عملیات یک سند حسابداری استهلاک ایجاد می‌کند."))
            return;

        try
        {
            var result = await AppServices.FixedAssets.RunDepreciationAsync(period);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت استهلاک انجام نشد.");
                return;
            }
            await AppServices.Audit.LogAsync("استهلاک", "asset", null,
                $"استهلاک دوره {UiFormat.Date(period)} به مبلغ {UiFormat.Money(result.Value)} ثبت شد.");
            UiMessage.Info($"استهلاک به مبلغ {UiFormat.MoneyWithUnit(result.Value)} ثبت و سند آن ایجاد شد.",
                "استهلاک دارایی");
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت استهلاک با خطا مواجه شد:\n" + ex.Message);
        }
    }
}
