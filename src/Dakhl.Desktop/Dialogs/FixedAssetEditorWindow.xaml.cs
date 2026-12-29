using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dakhl.Application;
using Dakhl.Desktop.Infrastructure;
using Dakhl.Domain;

namespace Dakhl.Desktop.Dialogs;

public partial class FixedAssetEditorWindow : Window
{
    private readonly int _assetId;

    public FixedAssetEditorWindow()
    {
        InitializeComponent();
        PurchaseDatePicker.SelectedDate = DateTime.Today;
        Loaded += async (_, _) => await LoadAsync();
        CostBox.TextChanged += OnAmountChanged;
        SalvageBox.TextChanged += OnAmountChanged;
        LifeBox.TextChanged += OnAmountChanged;
        MethodCombo.SelectionChanged += OnAmountChanged;
    }

    public FixedAssetEditorWindow(int assetId) : this()
    {
        _assetId = assetId;
        HeaderTitle.Text = "ویرایش دارایی ثابت";
        HeaderSubtitle.Text = "اطلاعات دارایی را اصلاح کنید";
        SaveLabel.Text = "ذخیره تغییرات";
    }

    private async Task LoadAsync()
    {
        try
        {
            if (_assetId == 0)
            {
                CodeBox.Text = FaText.Digits(await AppServices.FixedAssets.GetNextCodeAsync());
                UpdateHint();
                return;
            }

            var asset = await AppServices.FixedAssets.GetByIdAsync(_assetId);
            if (asset is null)
            {
                UiMessage.Error("دارایی مورد نظر یافت نشد.");
                Close();
                return;
            }

            CodeBox.Text = FaText.Digits(asset.Code);
            NameBox.Text = FaText.Digits(asset.Name);
            CategoryBox.Text = FaText.Digits(asset.Category ?? "");
            PurchaseDatePicker.SelectedDate = asset.PurchaseDate;
            CostBox.Text = UiFormat.Money(asset.Cost);
            SalvageBox.Text = UiFormat.Money(asset.SalvageValue);
            LifeBox.Text = UiFormat.Number(asset.UsefulLifeMonths);
            SelectMethod(asset.DepreciationMethod);
            ActiveCheck.IsChecked = asset.IsActive;
            NotesBox.Text = FaText.Digits(asset.Notes ?? "");
            AccumulatedText.Text = "استهلاک ثبت‌شده تاکنون: " + UiFormat.Money(asset.AccumulatedDepreciation);
            AccumulatedText.Visibility = Visibility.Visible;
            UpdateHint();
        }
        catch (Exception ex)
        {
            UiMessage.Error("بارگذاری اطلاعات با خطا مواجه شد:\n" + ex.Message);
        }
    }

    private DepreciationMethod SelectedMethod =>
        MethodCombo.SelectedItem is ComboBoxItem { Tag: string tag } && int.TryParse(tag, out var value)
            ? (DepreciationMethod)value
            : DepreciationMethod.StraightLine;

    private void SelectMethod(DepreciationMethod method)
    {
        foreach (var item in MethodCombo.Items.OfType<ComboBoxItem>())
        {
            if (item.Tag is string tag && int.TryParse(tag, out var value) && value == (int)method)
            {
                MethodCombo.SelectedItem = item;
                return;
            }
        }
    }

    private void Method_Changed(object sender, SelectionChangedEventArgs e) => UpdateHint();

    private decimal EstimatedDepreciation
    {
        get
        {
            var asset = new FixedAsset
            {
                Cost = UiFormat.ParseAmount(CostBox.Text),
                SalvageValue = UiFormat.ParseAmount(SalvageBox.Text),
                UsefulLifeMonths = int.TryParse(Dakhl.Domain.FaText.NormalizeDigits(LifeBox.Text), out var life) ? life : 0,
                DepreciationMethod = SelectedMethod,
                AccumulatedDepreciation = 0m
            };
            return asset.DepreciationForElapsedMonths(0);
        }
    }

    private void OnAmountChanged(object sender, EventArgs e) => UpdateHint();

    private void UpdateHint()
    {
        if (DepreciationHint is null) return;
        DepreciationHint.Text = "استهلاک دوره: " + UiFormat.MoneyWithUnit(EstimatedDepreciation);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            UiMessage.Error("نام دارایی را وارد کنید.");
            return;
        }
        var cost = UiFormat.ParseAmount(CostBox.Text);
        if (cost <= 0)
        {
            UiMessage.Error("بهای تمام‌شده باید بیشتر از صفر باشد.");
            return;
        }
        if (!int.TryParse(Dakhl.Domain.FaText.NormalizeDigits(LifeBox.Text), out var life) || life <= 0 || life > 600)
        {
            UiMessage.Error("عمر مفید باید عددی بین ۱ تا ۶۰۰ ماه باشد.");
            return;
        }
        if (PurchaseDatePicker.SelectedDate is not DateTime purchase)
        {
            UiMessage.Error("تاریخ خرید را انتخاب کنید.");
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var asset = new FixedAsset
            {
                Id = _assetId,
                Code = FaText.NormalizeDigits(CodeBox.Text).Trim(),
                Name = FaText.NormalizeDigits(NameBox.Text).Trim(),
                Category = string.IsNullOrWhiteSpace(CategoryBox.Text) ? null : FaText.NormalizeDigits(CategoryBox.Text).Trim(),
                PurchaseDate = purchase,
                Cost = cost,
                SalvageValue = UiFormat.ParseAmount(SalvageBox.Text),
                UsefulLifeMonths = life,
                DepreciationMethod = SelectedMethod,
                IsActive = ActiveCheck.IsChecked == true,
                Notes = string.IsNullOrWhiteSpace(NotesBox.Text) ? null : FaText.NormalizeDigits(NotesBox.Text).Trim()
            };

            var result = await AppServices.FixedAssets.SaveAsync(asset);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره دارایی انجام نشد.");
                return;
            }

            await AppServices.Audit.LogAsync(_assetId == 0 ? "ایجاد" : "ویرایش", "asset", result.Value,
                $"دارایی ثابت «{asset.Name}» ذخیره شد.");
            UiMessage.Info(_assetId == 0 ? "دارایی ثابت با موفقیت ثبت شد." : "تغییرات دارایی ذخیره شد.",
                _assetId == 0 ? "ثبت دارایی" : "ویرایش دارایی");
            DialogResult = true;
        }
        catch (Exception ex)
        {
            UiMessage.Error("ذخیره دارایی با خطا مواجه شد:\n" + ex.Message);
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
