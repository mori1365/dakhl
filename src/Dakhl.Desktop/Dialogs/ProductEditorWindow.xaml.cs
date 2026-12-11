using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Input;
using Dakhl.Domain;
using Dakhl.Desktop.Infrastructure;

namespace Dakhl.Desktop.Dialogs;

public partial class ProductEditorWindow : Window
{
    private readonly int _productId;
    private Product? _existing;

    public ObservableCollection<AccountOption> SalesAccounts { get; } = new();
    public ObservableCollection<AccountOption> PurchaseAccounts { get; } = new();

    public ProductEditorWindow(int productId = 0)
    {
        InitializeComponent();
        _productId = productId;
        DataContext = this;
        Loaded += async (_, _) => await LoadAsync();
    }

    private async Task LoadAsync()
    {
        await LoadAccountsAsync();

        if (_productId == 0)
        {
            HeaderTitle.Text = "کالا / خدمت جدید";
            CodeBox.Text = await AppServices.Products.GetNextCodeAsync();
            TaxRateBox.Text = "10";
            SalePriceBox.Text = "0";
            PurchasePriceBox.Text = "0";
            ReorderLevelBox.Text = "0";
            TrackInventoryCheck.IsChecked = true;
            return;
        }

        var product = await AppServices.Products.GetByIdAsync(_productId);
        if (product is null)
        {
            UiMessage.Error("کالا یا خدمت مورد نظر یافت نشد.");
            Close();
            return;
        }

        _existing = product;
        HeaderTitle.Text = $"ویرایش {product.Name}";
        CodeBox.Text = product.Code;
        NameBox.Text = product.Name;
        UnitBox.Text = product.Unit ?? "";
        CategoryBox.Text = product.Category ?? "";
        BarcodeBox.Text = product.Barcode ?? "";
        SalePriceBox.Text = product.SalePrice.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        PurchasePriceBox.Text = product.PurchasePrice.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        TaxRateBox.Text = product.TaxRate.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
        NotesBox.Text = product.Notes ?? "";
        ReorderLevelBox.Text = product.ReorderLevel.ToString("0.##",
            System.Globalization.CultureInfo.InvariantCulture);
        TrackInventoryCheck.IsChecked = product.TrackInventory;
        IsServiceCheck.IsChecked = product.IsService;
        IsActiveCheck.IsChecked = product.IsActive;
        if (product.SalesAccountId is int salesId) SalesAccountCombo.SelectedValue = salesId;
        if (product.PurchaseAccountId is int purchaseId) PurchaseAccountCombo.SelectedValue = purchaseId;

        if (product.TracksStock)
        {
            CurrentStockText.Text = $"موجودی فعلی: {UiFormat.Number(product.StockQuantity)} {product.UnitName}" +
                                    $"  ·  میانگین بهای تمام شده: {UiFormat.Money(product.AverageCost)}";
            CurrentStockText.Visibility = Visibility.Visible;
        }
    }

    private async Task LoadAccountsAsync()
    {
        var accounts = await AppServices.Accounts.GetAllAsync();
        SalesAccounts.Clear();
        PurchaseAccounts.Clear();
        foreach (var account in accounts.Where(a => a.IsPostable && a.IsActive && a.Type == AccountType.Revenue)
                     .OrderBy(a => a.Code))
            SalesAccounts.Add(new AccountOption { Id = account.Id, Code = account.Code, Name = account.Name, Display = $"{account.Code} — {account.Name}" });
        foreach (var account in accounts.Where(a => a.IsPostable && a.IsActive && a.Type == AccountType.Expense)
                     .OrderBy(a => a.Code))
            PurchaseAccounts.Add(new AccountOption { Id = account.Id, Code = account.Code, Name = account.Name, Display = $"{account.Code} — {account.Name}" });

        SalesAccountCombo.ItemsSource = SalesAccounts;
        PurchaseAccountCombo.ItemsSource = PurchaseAccounts;
        if (_productId == 0)
        {
            SalesAccountCombo.SelectedValue = SalesAccounts.FirstOrDefault(a => a.Code == "4101")?.Id
                ?? SalesAccounts.FirstOrDefault()?.Id;
            PurchaseAccountCombo.SelectedValue = PurchaseAccounts.FirstOrDefault(a => a.Code == "5101")?.Id
                ?? PurchaseAccounts.FirstOrDefault()?.Id;
        }
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(CodeBox.Text))
        {
            UiMessage.Error("کد کالا یا خدمت را وارد کنید.");
            CodeBox.Focus();
            return;
        }
        if (string.IsNullOrWhiteSpace(NameBox.Text))
        {
            UiMessage.Error("نام کالا یا خدمت را وارد کنید.");
            NameBox.Focus();
            return;
        }

        SaveButton.IsEnabled = false;
        try
        {
            var product = new Product
            {
                Id = _existing?.Id ?? 0,
                Code = CodeBox.Text.Trim(),
                Name = NameBox.Text.Trim(),
                Unit = UnitBox.Text.Trim(),
                Category = CategoryBox.Text.Trim(),
                Barcode = BarcodeBox.Text.Trim(),
                SalePrice = UiFormat.ParseAmount(SalePriceBox.Text),
                PurchasePrice = UiFormat.ParseAmount(PurchasePriceBox.Text),
                TaxRate = UiFormat.ParseAmount(TaxRateBox.Text),
                IsService = IsServiceCheck.IsChecked == true,
                IsActive = IsActiveCheck.IsChecked == true,
                TrackInventory = IsServiceCheck.IsChecked != true && TrackInventoryCheck.IsChecked == true,
                ReorderLevel = UiFormat.ParseAmount(ReorderLevelBox.Text),
                SalesAccountId = SalesAccountCombo.SelectedValue as int?,
                PurchaseAccountId = PurchaseAccountCombo.SelectedValue as int?,
                Notes = NotesBox.Text.Trim()
            };

            var result = await AppServices.Products.SaveAsync(product);
            if (!result.Success)
            {
                UiMessage.Error(result.Error ?? "ذخیره کالا انجام نشد.");
                return;
            }

            await AppServices.Audit.LogAsync(_existing is null ? "ایجاد" : "ویرایش", "product", product.Id,
                $"کالا/خدمت «{product.Name}» ذخیره شد.");
            DialogResult = true;
        }
        finally
        {
            SaveButton.IsEnabled = true;
        }
    }

    private void IsService_Changed(object sender, RoutedEventArgs e)
    {
        if (TrackInventoryCheck is null) return;
        var isService = IsServiceCheck.IsChecked == true;
        TrackInventoryCheck.IsEnabled = !isService;
        if (isService) TrackInventoryCheck.IsChecked = false;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();
    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e) => DragMove();

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
        else if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) Save_Click(this, new RoutedEventArgs());
    }
}