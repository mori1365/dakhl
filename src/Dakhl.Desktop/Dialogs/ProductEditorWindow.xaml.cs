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
            CodeBox.Text = FaText.Digits(await AppServices.Products.GetNextCodeAsync());
            TaxRateBox.Text = "۱۰";
            SalePriceBox.Text = "۰";
            PurchasePriceBox.Text = "۰";
            ReorderLevelBox.Text = "۰";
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
        HeaderTitle.Text = FaText.Digits($"ویرایش {product.Name}");
        CodeBox.Text = FaText.Digits(product.Code);
        NameBox.Text = FaText.Digits(product.Name);
        UnitBox.Text = FaText.Digits(product.Unit ?? "");
        CategoryBox.Text = FaText.Digits(product.Category ?? "");
        BarcodeBox.Text = FaText.Digits(product.Barcode ?? "");
        SalePriceBox.Text = UiFormat.Number(product.SalePrice, "0.##");
        PurchasePriceBox.Text = UiFormat.Number(product.PurchasePrice, "0.##");
        TaxRateBox.Text = UiFormat.Number(product.TaxRate, "0.##");
        NotesBox.Text = FaText.Digits(product.Notes ?? "");
        ReorderLevelBox.Text = UiFormat.Number(product.ReorderLevel, "0.##");
        TrackInventoryCheck.IsChecked = product.TrackInventory;
        IsServiceCheck.IsChecked = product.IsService;
        IsActiveCheck.IsChecked = product.IsActive;
        if (product.SalesAccountId is int salesId) SalesAccountCombo.SelectedValue = salesId;
        if (product.PurchaseAccountId is int purchaseId) PurchaseAccountCombo.SelectedValue = purchaseId;

        if (product.TracksStock)
        {
            CurrentStockText.Text = FaText.Digits($"موجودی فعلی: {UiFormat.Number(product.StockQuantity)} {product.UnitName}" +
                                    $"  ·  میانگین بهای تمام شده: {UiFormat.Money(product.AverageCost)}");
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
            SalesAccounts.Add(new AccountOption
            {
                Id = account.Id,
                Code = account.Code,
                Name = account.Name,
                Display = FaText.Digits($"{account.Code} — {account.Name}")
            });
        foreach (var account in accounts.Where(a => a.IsPostable && a.IsActive && a.Type == AccountType.Expense)
                     .OrderBy(a => a.Code))
            PurchaseAccounts.Add(new AccountOption
            {
                Id = account.Id,
                Code = account.Code,
                Name = account.Name,
                Display = FaText.Digits($"{account.Code} — {account.Name}")
            });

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
                Code = FaText.NormalizeDigits(CodeBox.Text).Trim(),
                Name = FaText.NormalizeDigits(NameBox.Text).Trim(),
                Unit = FaText.NormalizeDigits(UnitBox.Text).Trim(),
                Category = FaText.NormalizeDigits(CategoryBox.Text).Trim(),
                Barcode = FaText.NormalizeDigits(BarcodeBox.Text).Trim(),
                SalePrice = UiFormat.ParseAmount(SalePriceBox.Text),
                PurchasePrice = UiFormat.ParseAmount(PurchasePriceBox.Text),
                TaxRate = UiFormat.ParseAmount(TaxRateBox.Text),
                IsService = IsServiceCheck.IsChecked == true,
                IsActive = IsActiveCheck.IsChecked == true,
                TrackInventory = IsServiceCheck.IsChecked != true && TrackInventoryCheck.IsChecked == true,
                ReorderLevel = UiFormat.ParseAmount(ReorderLevelBox.Text),
                SalesAccountId = SalesAccountCombo.SelectedValue as int?,
                PurchaseAccountId = PurchaseAccountCombo.SelectedValue as int?,
                Notes = FaText.NormalizeDigits(NotesBox.Text).Trim()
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