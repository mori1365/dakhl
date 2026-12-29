namespace Dakhl.Domain;

public enum AccountType
{
    Asset = 1,
    Liability = 2,
    Equity = 3,
    Revenue = 4,
    Expense = 5
}

public enum PartyType
{
    Customer = 1,
    Supplier = 2,
    Both = 3,
    Employee = 4,
    Shareholder = 5,
    Other = 6
}

public enum InvoiceType
{
    Sale = 1,
    Purchase = 2,
    SaleReturn = 3,
    PurchaseReturn = 4
}

public enum PaymentType
{
    Cash = 1,
    Cheque = 2,
    Installment = 3,
    Combined = 4,
    Credit = 5
}

public enum InvoiceStatus
{
    Draft = 0,
    Posted = 1,
    Cancelled = 2,
    Proforma = 3,
    Converted = 4
}

public enum JournalStatus
{
    Draft = 0,
    Posted = 1,
    Reversed = 2
}

public enum JournalSource
{
    Manual = 1,
    Opening = 2,
    Invoice = 3,
    Transaction = 4,
    Cheque = 5,
    Installment = 6,
    Closing = 7,
    Depreciation = 8,
    Payroll = 9,
    Inventory = 10,
    AssetDisposal = 11
}

public enum DepreciationMethod
{
    StraightLine = 0,
    DecliningBalance = 1,
    SumOfYearsDigits = 2
}

public enum ChequeDirection
{
    Received = 1,
    Issued = 2
}

public enum ChequeStatus
{
    Pending = 1,
    Cleared = 2,
    Bounced = 3,
    Cancelled = 4
}

public enum InstallmentPlanStatus
{
    Active = 1,
    Completed = 2,
    Cancelled = 3
}

public enum InstallmentStatus
{
    Pending = 1,
    PartiallyPaid = 2,
    Paid = 3,
    Overdue = 4,
    ChequePending = 5,
    Cancelled = 6
}

public enum CashTransactionType
{
    Receipt = 1,
    Payment = 2,
    Transfer = 3,
    Deposit = 4,
    Withdrawal = 5
}

public enum PaymentMethod
{
    Cash = 1,
    Bank = 2,
    Cheque = 3
}

public enum InventoryMovementType
{
    In = 1,
    Out = 2
}

public enum PurchaseOrderStatus
{
    Draft = 0,
    Ordered = 1,
    Received = 2,
    Cancelled = 3
}

public enum UserRole
{
    Admin = 1,
    Accountant = 2,
    Seller = 3,
    Viewer = 4
}

[Flags]
public enum Permission
{
    None = 0,
    View = 1,
    ManageInvoices = 2,
    ManageParties = 4,
    ManageProducts = 8,
    ManageCheques = 16,
    ManageInstallments = 32,
    ManageTreasury = 64,
    ManageAccounting = 128,
    ViewReports = 256,
    ManageInventory = 512,
    ManageAssets = 1024,
    ManagePayroll = 2048,
    ManageSettings = 4096,
    ManageUsers = 8192,
    BackupRestore = 16384
}

public static class RolePermissions
{
    public const Permission All = Permission.View | Permission.ManageInvoices | Permission.ManageParties |
        Permission.ManageProducts | Permission.ManageCheques | Permission.ManageInstallments |
        Permission.ManageTreasury | Permission.ManageAccounting | Permission.ViewReports |
        Permission.ManageInventory | Permission.ManageAssets | Permission.ManagePayroll |
        Permission.ManageSettings | Permission.ManageUsers | Permission.BackupRestore;

    public static Permission For(UserRole role) => role switch
    {
        UserRole.Admin => All,
        UserRole.Accountant => Permission.View | Permission.ManageInvoices | Permission.ManageParties |
            Permission.ManageProducts | Permission.ManageCheques | Permission.ManageInstallments |
            Permission.ManageTreasury | Permission.ManageAccounting | Permission.ViewReports |
            Permission.ManageInventory | Permission.ManageAssets | Permission.ManagePayroll |
            Permission.ManageSettings,
        UserRole.Seller => Permission.View | Permission.ManageInvoices | Permission.ManageParties |
            Permission.ManageProducts | Permission.ManageCheques,
        UserRole.Viewer => Permission.View | Permission.ViewReports,
        _ => Permission.View
    };

    public static string DisplayName(UserRole role) => role switch
    {
        UserRole.Admin => "مدیر سیستم",
        UserRole.Accountant => "حسابدار",
        UserRole.Seller => "فروشنده",
        UserRole.Viewer => "فقط مشاهده",
        _ => role.ToString()
    };

    public static string Description(UserRole role) => role switch
    {
        UserRole.Admin => "دسترسی کامل به همه بخش‌ها، کاربران، پشتیبان‌گیری و بازیابی",
        UserRole.Accountant => "عملیات حسابداری، فاکتور، خزانه، انبار، حقوق و گزارش‌ها؛ بدون مدیریت کاربران و بازیابی",
        UserRole.Seller => "ثبت و پیگیری فاکتور فروش، اشخاص، کالاها و چک‌ها",
        UserRole.Viewer => "مشاهده اطلاعات و گزارش‌ها بدون امکان تغییر",
        _ => ""
    };
}

