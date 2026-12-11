namespace Dakhl.Desktop.Infrastructure;

/// <summary>One navigable page inside the shell menu.</summary>
public sealed record NavItem(string Key, string Title, string Icon);

/// <summary>A top-level menu category; only its items are shown in the second menu.</summary>
public sealed record NavGroup(string Key, string Title, string Icon, IReadOnlyList<NavItem> Items);

/// <summary>
/// Single source of truth for the two-level navigation. Both the vertical
/// (rail + submenu) and the horizontal (two rows) layouts are rendered from
/// this list, so adding a page only needs one edit here.
/// </summary>
public static class NavigationCatalog
{
    private const string HomeIcon = "M3,11 L12,3 L21,11 M5,10 V21 H19 V10";
    private const string WelcomeIcon = "M12,3 L14.5,9 L21,9.5 L16,13.8 L17.7,20.5 L12,16.8 L6.3,20.5 L8,13.8 L3,9.5 L9.5,9 Z";
    private const string InvoiceIcon = "M6,3 H18 V21 L15,18 L12,21 L9,18 L6,21 Z M9,8 H15 M9,12 H15";
    private const string ProductIcon = "M4,8 L8,4 H16 L20,8 V18 H4 Z M4,8 H20 M9,12 H15 M9,16 H13";
    private const string InventoryIcon = "M4,8 L12,3 L20,8 V19 H4 Z M4,8 H20 M8,8 V19 M16,8 V19 M4,13 H20";
    private const string PartyIcon = "M8,11 A3,3 0 1 0 8,5 A3,3 0 1 0 8,11 M2,20 C2,16 4.5,14 8,14 C11.5,14 14,16 14,20 M16,11 A3,3 0 1 0 16,5 M16,14 C19,14 22,16 22,20";
    private const string TreasuryIcon = "M3,9 L12,3 L21,9 M5,9 V19 M9,9 V19 M15,9 V19 M19,9 V19 M3,21 H21";
    private const string TransferIcon = "M4,7 H20 M16,3 L20,7 L16,11 M20,17 H4 M8,13 L4,17 L8,21";
    private const string ChequeIcon = "M4,3 H20 V21 H4 Z M7,7 H17 M7,12 H17 M7,16 H13";
    private const string InstallmentIcon = "M5,4 H19 V20 H5 Z M8,2 V6 M16,2 V6 M5,9 H19 M8,13 H16 M8,17 H13";
    private const string AccountingIcon = "M5,3 H19 V21 H5 Z M8,7 H16 M8,11 H12 M8,15 H12 M15,15 H16";
    private const string AssetIcon = "M4,8 L8,4 H16 L20,8 V18 H4 Z M8,12 H16 M8,16 H12";
    private const string PayrollIcon = "M8,11 A3,3 0 1 0 8,5 A3,3 0 1 0 8,11 M2,20 C2,16 4.5,14 8,14 C11.5,14 14,16 14,20 M17,4 H21 V12 H17 Z M18,7 H20 M18,10 H20";
    private const string ReportIcon = "M4,20 V10 M10,20 V4 M16,20 V14 M22,20 H2";
    private const string SettingsIcon = "M12,8 A4,4 0 1 0 12,16 A4,4 0 1 0 12,8 M12,2 V5 M12,19 V22 M2,12 H5 M19,12 H22 M5,5 L7,7 M17,17 L19,19 M19,5 L17,7 M7,17 L5,19";

    public static IReadOnlyList<NavGroup> Groups { get; } = new NavGroup[]
    {
        new("home", "خانه", HomeIcon, new NavItem[]
        {
            new("welcome", "صفحه اصلی", WelcomeIcon),
            new("dashboard", "داشبورد", HomeIcon)
        }),
        new("sales", "فروش و خرید", InvoiceIcon, new NavItem[]
        {
            new("invoices", "فاکتورها و فروش", InvoiceIcon),
            new("products", "کالاها و خدمات", ProductIcon),
            new("inventory", "انبار و موجودی", InventoryIcon),
            new("parties", "اشخاص و طرف حساب‌ها", PartyIcon)
        }),
        new("money", "خزانه و اعتبار", TreasuryIcon, new NavItem[]
        {
            new("treasury", "بانک و صندوق", TreasuryIcon),
            new("transactions", "تراکنش‌های مالی", TransferIcon),
            new("cheques", "مدیریت چک‌ها", ChequeIcon),
            new("installments", "دفتر اقساط", InstallmentIcon)
        }),
        new("accounting", "حسابداری", AccountingIcon, new NavItem[]
        {
            new("accounting", "دفترداری و کدینگ", AccountingIcon),
            new("assets", "دارایی‌های ثابت", AssetIcon),
            new("payroll", "حقوق و دستمزد", PayrollIcon),
            new("reports", "گزارش‌های مالی", ReportIcon)
        }),
        new("system", "سیستم", SettingsIcon, new NavItem[]
        {
            new("help", "راهنما و پشتیبانی", "M12,2 A10,10 0 1 0 12,22 A10,10 0 1 0 12,2 M9,9 A3,3 0 0 1 15,9 C15,11 13,11.5 13,14 M12,17 H12.01"),
            new("settings", "تنظیمات و پشتیبان‌گیری", SettingsIcon)
        })
    };

    public static NavGroup? FindGroupFor(string key) =>
        Groups.FirstOrDefault(group => group.Items.Any(item => item.Key == key));
}
