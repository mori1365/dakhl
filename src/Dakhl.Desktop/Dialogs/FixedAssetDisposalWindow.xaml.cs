using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class FixedAssetDisposalWindow : Window
{
    private readonly FixedAsset _asset;

    public FixedAssetDisposalWindow(FixedAsset asset)
    {
        InitializeComponent();
        _asset = asset;
        DatePicker.SelectedDate = DateTime.Today;
        AssetTitleText.Text = FaText.Digits($"{asset.Name} ({asset.Code})");
        BookValueText.Text = FaText.Digits(
            $"بهای تمام‌شده: {UiFormat.MoneyWithUnit(asset.Cost)}  ·  استهلاک انباشته: {UiFormat.MoneyWithUnit(asset.AccumulatedDepreciation)}  ·  ارزش دفتری: {UiFormat.MoneyWithUnit(asset.BookValue)}");
        UpdateResult();
    }

    private void Proceeds_Changed(object sender, TextChangedEventArgs e) => UpdateResult();

    private void UpdateResult()
    {
        if (ResultText is null) return;
        var proceeds = UiFormat.ParseAmount(ProceedsBox.Text);
        var difference = proceeds - _asset.BookValue;
        if (difference > 0.009m)
            ResultText.Text = $"سود واگذاری: {UiFormat.MoneyWithUnit(difference)} به حساب سایر درآمدها منظور می‌شود.";
        else if (difference < -0.009m)
            ResultText.Text = $"زیان واگذاری: {UiFormat.MoneyWithUnit(Math.Abs(difference))} به حساب سایر هزینه‌ها منظور می‌شود.";
        else
            ResultText.Text = "مبلغ واگذاری برابر ارزش دفتری است و سود یا زیانی ثبت نمی‌شود.";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (DatePicker.SelectedDate is not DateTime date)
        {
            UiMessage.Error("تاریخ واگذاری را انتخاب کنید.");
            return;
        }
        var proceeds = UiFormat.ParseAmount(ProceedsBox.Text);
        if (proceeds < 0)
        {
            UiMessage.Error("مبلغ واگذاری نمی‌تواند منفی باشد.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var result = await AppServices.FixedAssets.DisposeAsync(_asset.Id, date, proceeds);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ثبت واگذاری انجام نشد.");
                return;
            }
            await AppServices.Audit.LogAsync("واگذاری", "asset", _asset.Id,
                $"دارایی «{_asset.Name}» با مبلغ {UiFormat.Money(proceeds)} واگذار شد.");
            UiMessage.Info("واگذاری دارایی ثبت و سند حسابداری آن صادر شد.", "دارایی ثابت");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ثبت واگذاری با خطا مواجه شد:\n" + ex.Message);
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
