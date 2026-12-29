namespace Dakhl.Domain;

public sealed class Account
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AccountType Type { get; set; }
    public int? ParentId { get; set; }
    public int Level { get; set; } = 1;
    public bool IsPostable { get; set; } = true;
    public bool IsActive { get; set; } = true;
    public string? Description { get; set; }
    public decimal Balance { get; set; }
    public List<Account> Children { get; set; } = new();

    public string TypeName => Type switch
    {
        AccountType.Asset => "دارایی",
        AccountType.Liability => "بدهی",
        AccountType.Equity => "سرمایه",
        AccountType.Revenue => "درآمد",
        AccountType.Expense => "هزینه",
        _ => "نامشخص"
    };
}

public sealed class Party
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public PartyType Type { get; set; } = PartyType.Customer;
    public string? NationalId { get; set; }
    public string? EconomicCode { get; set; }
    public string? Phone { get; set; }
    public string? Mobile { get; set; }
    public string? Email { get; set; }
    public string? Address { get; set; }
    public string? PostalCode { get; set; }
    public decimal CreditLimit { get; set; }
    public decimal OpeningBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public decimal Receivable { get; set; }
    public decimal Payable { get; set; }
    public decimal Balance => Receivable - Payable;

    public string TypeName => Type switch
    {
        PartyType.Customer => "مشتری",
        PartyType.Supplier => "تامین‌کننده",
        PartyType.Both => "مشتری و تامین‌کننده",
        PartyType.Employee => "پرسنل",
        PartyType.Shareholder => "سهامدار",
        _ => "سایر"
    };
}

public sealed class Product
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Unit { get; set; }
    public string? Category { get; set; }
    public string? Barcode { get; set; }
    public decimal SalePrice { get; set; }
    public decimal PurchasePrice { get; set; }
    public decimal TaxRate { get; set; }
    public bool IsService { get; set; }
    public bool IsActive { get; set; } = true;
    public int? SalesAccountId { get; set; }
    public string SalesAccountName { get; set; } = string.Empty;
    public int? PurchaseAccountId { get; set; }
    public string PurchaseAccountName { get; set; } = string.Empty;
    public string? Notes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    // انبار و موجودی
    public bool TrackInventory { get; set; } = true;
    public decimal StockQuantity { get; set; }
    public decimal AverageCost { get; set; }
    public decimal ReorderLevel { get; set; }

    public string Display => string.IsNullOrWhiteSpace(Code) ? Name : $"{Code} — {Name}";
    public string TypeName => IsService ? "خدمت" : "کالا";
    public string UnitName => string.IsNullOrWhiteSpace(Unit) ? "—" : Unit;
    public string SalesAccountDisplay => string.IsNullOrWhiteSpace(SalesAccountName) ? "—" : SalesAccountName;
    public string PurchaseAccountDisplay => string.IsNullOrWhiteSpace(PurchaseAccountName) ? "—" : PurchaseAccountName;
    public string ActiveActionText => IsActive ? "غیرفعال" : "فعال‌سازی";
    public string StatusName => IsActive ? "فعال" : "غیرفعال";
    public bool TracksStock => !IsService && TrackInventory;
    public decimal StockValue => Math.Round(StockQuantity * AverageCost, 2);
    public bool IsLowStock => TracksStock && StockQuantity <= ReorderLevel;
    public bool IsOutOfStock => TracksStock && StockQuantity <= 0;
    public string StockStatusName => !TracksStock ? "بدون انبار" : IsOutOfStock ? "ناموجود" : IsLowStock ? "کم‌موجود" : "موجود";

    public override string ToString() => Display;
}

public sealed class Warehouse
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public string Display => Name;
    public string StatusName => IsActive ? "فعال" : "غیرفعال";
    public string DefaultName => IsDefault ? "پیش‌فرض" : "—";
    public override string ToString() => Name;
}

public sealed class InventoryMovement
{
    public int Id { get; set; }
    public DateTime MovementDate { get; set; } = DateTime.Today;
    public int ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string ProductCode { get; set; } = string.Empty;
    public int? WarehouseId { get; set; }
    public string WarehouseName { get; set; } = string.Empty;
    public InventoryMovementType Type { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal TotalCost { get; set; }
    public string SourceType { get; set; } = string.Empty;
    public int? SourceId { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string? SerialNumber { get; set; }
    public DateTime? ExpiryDate { get; set; }
    public decimal RemainingQuantity { get; set; }

    public bool IsIn => Type == InventoryMovementType.In;
    public decimal SignedQuantity => IsIn ? Quantity : -Quantity;
    public string TypeName => IsIn ? "ورود" : "خروج";
    public string ExpiryDateText => ExpiryDate.HasValue ? FaText.Date(ExpiryDate.Value) : "—";
    public string DateText => FaText.Date(MovementDate);
    public string SourceName => SourceType switch
    {
        "purchase" => "خرید",
        "sale" => "فروش",
        "sale_return" => "برگشت از فروش",
        "purchase_return" => "برگشت از خرید",
        "adjustment" => "اصلاح موجودی",
        "opening" => "موجودی اولیه",
        "transfer" => "انتقال انبار",
        _ => "—"
    };
}


public sealed class PurchaseOrder
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateTime OrderDate { get; set; } = DateTime.Today;
    public DateTime? ExpectedDate { get; set; }
    public int? PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public PurchaseOrderStatus Status { get; set; } = PurchaseOrderStatus.Draft;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<PurchaseOrderLine> Lines { get; set; } = new();

    public decimal TotalAmount => Lines.Sum(x => x.LineTotal);
    public string StatusName => Status switch
    {
        PurchaseOrderStatus.Draft => "پیش‌نویس",
        PurchaseOrderStatus.Ordered => "سفارش داده شده",
        PurchaseOrderStatus.Received => "دریافت شده",
        PurchaseOrderStatus.Cancelled => "باطل شده",
        _ => "-"
    };
}

public sealed class PurchaseOrderLine
{
    public int Id { get; set; }
    public int PurchaseOrderId { get; set; }
    public int? ProductId { get; set; }
    public string ProductName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal LineTotal => Math.Round(Quantity * UnitPrice, 2);
}
public sealed class JournalEntry
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateTime EntryDate { get; set; } = DateTime.Today;
    public string Description { get; set; } = string.Empty;
    public JournalSource Source { get; set; } = JournalSource.Manual;
    public int? SourceId { get; set; }
    public JournalStatus Status { get; set; } = JournalStatus.Posted;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? PostedAt { get; set; }
    public List<JournalLine> Lines { get; set; } = new();
    public decimal TotalDebit => Lines.Sum(x => x.Debit);
    public decimal TotalCredit => Lines.Sum(x => x.Credit);
    public string StatusName => Status switch
    {
        JournalStatus.Draft => "پیش‌نویس",
        JournalStatus.Posted => "ثبت شده",
        JournalStatus.Reversed => "برگشت خورده",
        _ => "-"
    };
}

public sealed class JournalLine
{
    public int Id { get; set; }
    public int EntryId { get; set; }
    public int AccountId { get; set; }
    public string AccountCode { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public int? PartyId { get; set; }
    public string? PartyName { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public string? Description { get; set; }
}

public sealed class Invoice
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public InvoiceType Type { get; set; } = InvoiceType.Sale;
    public DateTime InvoiceDate { get; set; } = DateTime.Today;
    public DateTime? DueDate { get; set; }
    public int PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public PaymentType PaymentType { get; set; } = PaymentType.Cash;
    public int? CashboxId { get; set; }
    public int? BankAccountId { get; set; }
    public string? Description { get; set; }
    public decimal Subtotal { get; set; }
    public decimal DiscountTotal { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal Total { get; set; }
    public decimal PaidAmount { get; set; }
    public decimal Remaining => Math.Max(0, Total - PaidAmount);
    public InvoiceStatus Status { get; set; } = InvoiceStatus.Posted;
    public int? JournalEntryId { get; set; }
    public int? ConvertedInvoiceId { get; set; }
    public bool IsReconciled { get; set; }
    public DateTime? ReconciledAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<InvoiceLine> Lines { get; set; } = new();
    public List<InvoiceCashPayment> CashPayments { get; set; } = new();
    public List<InvoiceChequePayment> ChequePayments { get; set; } = new();
    public List<InvoiceInstallmentPayment> InstallmentPayments { get; set; } = new();

    // اطلاعات تکمیلی پرداخت چکی
    public string? ChequeNumber { get; set; }
    public string? ChequeSerial { get; set; }
    public string? ChequeBankName { get; set; }
    public string? ChequeAccountNumber { get; set; }
    public DateTime? ChequeDueDate { get; set; }
    public int? DepositBankAccountId { get; set; }

    // اطلاعات تکمیلی پرداخت اقساطی
    public int InstallmentCount { get; set; }
    public DateTime? FirstInstallmentDate { get; set; }
    public decimal DownPayment { get; set; }
    public int? DownPaymentCashboxId { get; set; }
    public int? DownPaymentBankAccountId { get; set; }

    // مبالغ پرداخت ترکیبی (نقد + چک + اقساط)
    public decimal CashAmount { get; set; }
    public decimal ChequeAmount { get; set; }
    public decimal InstallmentAmount { get; set; }

    public bool IsSale => Type is InvoiceType.Sale or InvoiceType.SaleReturn;
    public bool IsReturn => Type is InvoiceType.SaleReturn or InvoiceType.PurchaseReturn;
    public string TypeName => Type switch
    {
        InvoiceType.Sale => "فروش",
        InvoiceType.Purchase => "خرید",
        InvoiceType.SaleReturn => "برگشت از فروش",
        InvoiceType.PurchaseReturn => "برگشت از خرید",
        _ => "-"
    };
    public string PaymentTypeName => PaymentType switch
    {
        PaymentType.Cash => "نقدی",
        PaymentType.Cheque => "چکی",
        PaymentType.Installment => "قسطی",
        PaymentType.Combined => "ترکیبی",
        PaymentType.Credit => "نسیه",
        _ => "-"
    };
    public string StatusName => Status switch
    {
        InvoiceStatus.Draft => "پیش‌نویس",
        InvoiceStatus.Posted => "ثبت شده",
        InvoiceStatus.Cancelled => "لغو شده",
        InvoiceStatus.Proforma => "پیش‌فاکتور",
        InvoiceStatus.Converted => "تبدیل به فاکتور",
        _ => "-"
    };
    public bool IsProforma => Status == InvoiceStatus.Proforma;
    public string PartyNameOrWalkIn => string.IsNullOrWhiteSpace(PartyName) ? "مشتری متفرقه" : PartyName;
}

public sealed class InvoiceCashPayment
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public decimal Amount { get; set; }
    public int? CashboxId { get; set; }
    public int? BankAccountId { get; set; }
    public string? Description { get; set; }
}

public sealed class InvoiceChequePayment
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public string? Serial { get; set; }
    public string? SayadId { get; set; }
    public string BankName { get; set; } = string.Empty;
    public string? AccountNumber { get; set; }
    public decimal Amount { get; set; }
    public DateTime? DueDate { get; set; }
    public int? DepositBankAccountId { get; set; }
}

public sealed class InvoiceInstallmentPayment
{
    public int Id { get; set; }
    public decimal Amount { get; set; }
    public DateTime? DueDate { get; set; }
}

public sealed class InvoiceLine
{
    public int Id { get; set; }
    public int InvoiceId { get; set; }
    public int? ProductId { get; set; }
    public string? ProductName { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
    public int AccountId { get; set; }
    public string AccountName { get; set; } = string.Empty;
    public decimal NetAmount => Math.Round((Quantity * UnitPrice) - Discount, 2);
    public decimal TaxAmount => Math.Round(NetAmount * TaxRate / 100m, 2);
    public decimal LineTotal => NetAmount + TaxAmount;
}

public sealed class Cheque
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public string? Serial { get; set; }
    public string? SayadId { get; set; }
    public ChequeDirection Direction { get; set; }
    public ChequeStatus Status { get; set; } = ChequeStatus.Pending;
    public int? PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string? AccountNumber { get; set; }
    public decimal Amount { get; set; }
    public DateTime IssueDate { get; set; } = DateTime.Today;
    public DateTime DueDate { get; set; } = DateTime.Today;
    public int? InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
    public int? InstallmentId { get; set; }
    public int? BankAccountId { get; set; }
    public string? Description { get; set; }
    public int? JournalEntryId { get; set; }
    public int? SettlementJournalId { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public DateTime? SettledAt { get; set; }
    public bool IsGuarantee { get; set; }
    public decimal SettledAmount { get; set; }

    public decimal RemainingAmount => Math.Max(0, Amount - SettledAmount);
    public string DirectionName => Direction == ChequeDirection.Received ? "دریافتی" : "پرداختی";
    public string TypeName => IsGuarantee ? "ضمانتی" : "عادی";
    public string StatusName => Status switch
    {
        ChequeStatus.Pending when SettledAmount > 0 && SettledAmount < Amount => "وصول جزئی",
        ChequeStatus.Pending => "در انتظار",
        ChequeStatus.Cleared => "وصول شده",
        ChequeStatus.Bounced => "برگشتی",
        ChequeStatus.Cancelled => "باطل شده",
        _ => "-"
    };
    public bool IsOverdue => Status == ChequeStatus.Pending && DueDate.Date < DateTime.Today;
}

public sealed class InstallmentPlan
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public int? InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
    public int PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public ChequeDirection Direction { get; set; } = ChequeDirection.Received;
    public decimal TotalAmount { get; set; }
    public decimal DownPayment { get; set; }
    public decimal FinancedAmount { get; set; }
    public int InstallmentCount { get; set; }
    public DateTime StartDate { get; set; }
    public InstallmentPlanStatus Status { get; set; } = InstallmentPlanStatus.Active;
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<Installment> Installments { get; set; } = new();
    public decimal PaidAmount => DownPayment + Installments.Sum(x => x.PaidAmount);
    public decimal Remaining => Math.Max(0, TotalAmount - PaidAmount);
    public decimal Progress => TotalAmount <= 0 ? 0 : Math.Round(PaidAmount / TotalAmount * 100, 1);
    public string DirectionName => Direction == ChequeDirection.Received ? "دریافتنی" : "پرداختنی";
    public string StatusName => Status switch
    {
        InstallmentPlanStatus.Active => "فعال",
        InstallmentPlanStatus.Completed => "تسویه شده",
        InstallmentPlanStatus.Cancelled => "لغو شده",
        _ => "-"
    };
    public string NextDueText
    {
        get
        {
            var next = Installments.Where(x => x.Status != InstallmentStatus.Paid && x.Status != InstallmentStatus.Cancelled)
                .OrderBy(x => x.DueDate).FirstOrDefault();
            return next is null ? "تسویه شده" : FaText.Date(next.DueDate);
        }
    }
}

public sealed class Installment
{
    public int Id { get; set; }
    public int PlanId { get; set; }
    public string? PlanNumber { get; set; }
    public string? PartyName { get; set; }
    public int Sequence { get; set; }
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public InstallmentStatus Status { get; set; } = InstallmentStatus.Pending;
    public DateTime? PaidDate { get; set; }
    public int? ChequeId { get; set; }
    public int? JournalEntryId { get; set; }
    public string StatusName => Status switch
    {
        InstallmentStatus.Pending => "پرداخت نشده",
        InstallmentStatus.PartiallyPaid => "پرداخت جزئی",
        InstallmentStatus.Paid => "پرداخت شده",
        InstallmentStatus.Overdue => "معوق",
        InstallmentStatus.ChequePending => "در انتظار چک",
        InstallmentStatus.Cancelled => "لغو شده",
        _ => "-"
    };
    public bool IsOverdue => (Status is InstallmentStatus.Pending or InstallmentStatus.PartiallyPaid or InstallmentStatus.Overdue) && DueDate.Date < DateTime.Today;
    public decimal Remaining => Math.Max(0, Amount - PaidAmount);
}

public sealed class BankAccount
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string BankName { get; set; } = string.Empty;
    public string? BankCode { get; set; }
    public string? AccountNumber { get; set; }
    public string? Branch { get; set; }
    public string? Iban { get; set; }
    public int GlAccountId { get; set; }
    public string? GlAccountName { get; set; }
    public decimal OpeningBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public decimal Balance { get; set; }
}

public sealed class Cashbox
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Responsible { get; set; }
    public int GlAccountId { get; set; }
    public string? GlAccountName { get; set; }
    public decimal OpeningBalance { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public decimal Balance { get; set; }
}

public sealed class CashTransaction
{
    public int Id { get; set; }
    public string Number { get; set; } = string.Empty;
    public DateTime TransactionDate { get; set; } = DateTime.Today;
    public CashTransactionType Type { get; set; }
    public PaymentMethod Method { get; set; }
    public int? PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public int? InvoiceId { get; set; }
    public string? InvoiceNumber { get; set; }
    public int? ChequeId { get; set; }
    public int? InstallmentId { get; set; }
    public int? CashboxId { get; set; }
    public string CashboxName { get; set; } = string.Empty;
    public int? BankAccountId { get; set; }
    public string BankName { get; set; } = string.Empty;
    public int? CounterCashboxId { get; set; }
    public int? CounterBankAccountId { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
    public string? Reference { get; set; }
    public int? JournalEntryId { get; set; }
    public bool IsReconciled { get; set; }
    public DateTime? ReconciledAt { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public string TypeName => Type switch
    {
        CashTransactionType.Receipt => "دریافت",
        CashTransactionType.Payment => "پرداخت",
        CashTransactionType.Transfer => "انتقال",
        CashTransactionType.Deposit => "واریز",
        CashTransactionType.Withdrawal => "برداشت",
        _ => "-"
    };
    public string MethodName => Method switch
    {
        PaymentMethod.Cash => "نقدی",
        PaymentMethod.Bank => "بانکی",
        PaymentMethod.Cheque => "چک",
        _ => "-"
    };
}

public sealed class Attachment
{
    public int Id { get; set; }
    public string OwnerType { get; set; } = string.Empty;
    public int OwnerId { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string StoredPath { get; set; } = string.Empty;
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public string SizeText => SizeBytes switch
    {
        >= 1024 * 1024 => FaText.Number(SizeBytes / 1024d / 1024d, "N1") + " مگابایت",
        >= 1024 => FaText.Number(SizeBytes / 1024d, "N0") + " کیلوبایت",
        _ => FaText.Number(SizeBytes) + " بایت"
    };
    public string CreatedText => FaText.Date(CreatedAt, "yyyy/MM/dd HH:mm");
}

public sealed class AuditEntry
{
    public int Id { get; set; }
    public DateTime OccurredAt { get; set; } = DateTime.Now;
    public string Action { get; set; } = string.Empty;
    public string EntityType { get; set; } = string.Empty;
    public int? EntityId { get; set; }
    public string? Description { get; set; }
    public string TimeText => FaText.Date(OccurredAt, "yyyy/MM/dd HH:mm");
    public string EntityTypeName => EntityType switch
    {
        "invoice" => "فاکتور",
        "journal" => "سند حسابداری",
        "party" => "شخص",
        "product" => "کالا/خدمت",
        "transaction" => "تراکنش",
        "cheque" => "چک",
        "installment" => "قسط",
        "settings" => "تنظیمات",
        "year" => "سال مالی",
        "asset" => "دارایی ثابت",
        "payroll" => "حقوق و دستمزد",
        "recurring_invoice" => "فاکتور تکرارشونده",
        "user" => "کاربر",
        _ => EntityType
    };
}

public sealed class FixedAsset
{
    public int Id { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Category { get; set; }
    public DateTime PurchaseDate { get; set; } = DateTime.Today;
    public decimal Cost { get; set; }
    public decimal SalvageValue { get; set; }
    public int UsefulLifeMonths { get; set; } = 60;
    public decimal AccumulatedDepreciation { get; set; }
    public DateTime? LastDepreciationDate { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DepreciationMethod DepreciationMethod { get; set; } = DepreciationMethod.StraightLine;
    public DateTime? DisposalDate { get; set; }
    public decimal DisposalAmount { get; set; }
    public int? DisposalJournalId { get; set; }

    public decimal MonthlyDepreciation => DepreciationForElapsedMonths(0);
    public decimal DepreciableBase => Math.Max(0m, Cost - SalvageValue);
    public decimal BookValue => Math.Max(0m, Cost - AccumulatedDepreciation);
    public decimal RemainingDepreciation => Math.Max(0m, DepreciableBase - AccumulatedDepreciation);

    public decimal DepreciationForElapsedMonths(int elapsedMonths)
    {
        if (UsefulLifeMonths <= 0 || DepreciableBase <= 0) return 0m;
        switch (DepreciationMethod)
        {
            case DepreciationMethod.DecliningBalance:
                var declineRate = 2m / UsefulLifeMonths;
                return Math.Round(BookValue * declineRate, 2);
            case DepreciationMethod.SumOfYearsDigits:
                var remaining = Math.Max(1, UsefulLifeMonths - Math.Max(0, elapsedMonths));
                var weightSum = UsefulLifeMonths * (UsefulLifeMonths + 1m) / 2m;
                return Math.Round(DepreciableBase * remaining / weightSum, 2);
            default:
                return Math.Round(DepreciableBase / UsefulLifeMonths, 2);
        }
    }

    public string MethodName => DepreciationMethod switch
    {
        DepreciationMethod.DecliningBalance => "نزولی",
        DepreciationMethod.SumOfYearsDigits => "مجموع ارقام سنوات",
        _ => "خط مستقیم"
    };
    public bool IsDisposed => DisposalDate is not null;
    public string StatusName => IsDisposed ? "واگذار شده" : IsActive ? "فعال" : "غیرفعال";
}

public sealed class RecurringInvoice
{
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public int? SourceInvoiceId { get; set; }
    public int PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public InvoiceType Type { get; set; } = InvoiceType.Sale;
    public string? Description { get; set; }
    public int IntervalMonths { get; set; } = 1;
    public DateTime NextDate { get; set; } = DateTime.Today;
    public bool IsActive { get; set; } = true;
    public DateTime? LastGeneratedAt { get; set; }
    public string? LastError { get; set; }
    public DateTime CreatedAt { get; set; } = DateTime.Now;
    public List<RecurringInvoiceLine> Lines { get; set; } = new();

    public string TypeName => Type switch
    {
        InvoiceType.Purchase => "خرید",
        InvoiceType.SaleReturn => "برگشت از فروش",
        InvoiceType.PurchaseReturn => "برگشت از خرید",
        _ => "فروش"
    };
    public string IntervalText => IntervalMonths <= 1 ? "ماهانه" :
        IntervalMonths == 12 ? "سالانه" : $"{FaText.Number(IntervalMonths)} ماهه";
    public string NextDateText => FaText.Date(NextDate);
    public string StatusName => !IsActive ? "متوقف" : string.IsNullOrWhiteSpace(LastError) ? "فعال" : "خطا";
    public string LastGeneratedText => LastGeneratedAt is null ? "—" : FaText.Date(LastGeneratedAt.Value, "yyyy/MM/dd HH:mm");
    public decimal Total => Lines.Sum(x => x.LineTotal);
    public string Summary => $"{PartyName} — {FaText.Number(Lines.Count)} ردیف — {FaText.Number(Total)} ریال";
}

public sealed class RecurringInvoiceLine
{
    public int Id { get; set; }
    public int RecurringId { get; set; }
    public int? ProductId { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; } = 1;
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxRate { get; set; }
    public int AccountId { get; set; }
    public decimal NetAmount => Math.Round((Quantity * UnitPrice) - Discount, 2);
    public decimal TaxAmount => Math.Round(NetAmount * TaxRate / 100m, 2);
    public decimal LineTotal => NetAmount + TaxAmount;
}

public sealed class AppUser
{
    public int Id { get; set; }
    public string Username { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public UserRole Role { get; set; } = UserRole.Viewer;
    public string? PinHash { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; } = DateTime.Now;

    public string RoleName => RolePermissions.DisplayName(Role);
    public bool HasPin => !string.IsNullOrWhiteSpace(PinHash);
    public string PinStatus => HasPin ? "دارد" : "بدون رمز";
    public string StatusName => IsActive ? "فعال" : "غیرفعال";
    public string Display => $"{DisplayName} — {RoleName}";
}

public sealed class PayrollEntry
{
    public int Id { get; set; }
    public DateTime PayDate { get; set; } = DateTime.Today;
    public int PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public decimal BaseSalary { get; set; }
    public decimal Allowances { get; set; }
    public decimal Overtime { get; set; }
    public decimal Insurance { get; set; }
    public decimal Tax { get; set; }
    public decimal Deductions { get; set; }
    public decimal LeaveDays { get; set; }
    public string? Description { get; set; }
    public int? JournalEntryId { get; set; }

    public decimal Gross => BaseSalary + Allowances + Overtime;
    public decimal TotalDeductions => Deductions + Insurance + Tax;
    public decimal Net => Gross - TotalDeductions;
    public string DateText => FaText.Date(PayDate);
    public string NetText => FaText.Number(Net);
}
