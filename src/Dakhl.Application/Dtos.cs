using System.Globalization;
using Dakhl.Domain;

namespace Dakhl.Application;

public sealed class BankStatementLine
{
    public DateTime Date { get; set; }
    public decimal Amount { get; set; }
    public string Description { get; set; } = string.Empty;
    public string Reference { get; set; } = string.Empty;
}

public sealed class BankReconcileImportResult
{
    public int TotalLines { get; set; }
    public int MatchedCount { get; set; }
    public int UnmatchedCount => Math.Max(0, TotalLines - MatchedCount);
    public List<int> MatchedTransactionIds { get; set; } = new();
}

public sealed class DashboardData
{
    public decimal TodaySales { get; set; }
    public decimal MonthSales { get; set; }
    public decimal TotalReceivable { get; set; }
    public decimal TotalPayable { get; set; }
    public decimal CashBalance { get; set; }
    public decimal BankBalance { get; set; }
    public decimal MonthExpenses { get; set; }
    public int PendingChequesCount { get; set; }
    public decimal PendingChequesAmount { get; set; }
    public int OverdueInstallmentsCount { get; set; }
    public decimal OverdueInstallmentsAmount { get; set; }
    public int OpenInvoiceCount { get; set; }
    public List<Invoice> RecentInvoices { get; set; } = new();
    public List<Cheque> UpcomingCheques { get; set; } = new();
    public List<Installment> UpcomingInstallments { get; set; } = new();
    public List<CashTransaction> RecentTransactions { get; set; } = new();
    public List<MonthlyPoint> MonthlySales { get; set; } = new();
    public List<AccountBalanceSummary> AccountBalances { get; set; } = new();
}

public sealed class MonthlyPoint
{
    public string Label { get; set; } = string.Empty;
    public decimal Sales { get; set; }
    public decimal Purchases { get; set; }
}

public sealed class AccountBalanceSummary
{
    public string Name { get; set; } = string.Empty;
    public decimal Balance { get; set; }
    public decimal Share { get; set; }
}

public sealed class TrialBalanceRow
{
    public int AccountId { get; set; }
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public AccountType Type { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public decimal Balance => Debit - Credit;
    public string TypeName => Type switch
    {
        AccountType.Asset => "دارایی",
        AccountType.Liability => "بدهی",
        AccountType.Equity => "سرمایه",
        AccountType.Revenue => "درآمد",
        AccountType.Expense => "هزینه",
        _ => "-"
    };
}

public sealed class LedgerRow
{
    public DateTime Date { get; set; }
    public string EntryNumber { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string? PartyName { get; set; }
    public decimal Debit { get; set; }
    public decimal Credit { get; set; }
    public decimal Balance { get; set; }
}

public sealed class RelatedRecordRow
{
    public string Kind { get; set; } = string.Empty;
    public DateTime Date { get; set; }
    public string Number { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public string PartyName { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public int? AccountId { get; set; }
    public decimal Amount { get; set; }
    public string StatusName { get; set; } = string.Empty;
}

public sealed class RelatedRecordsResult
{
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public List<RelatedRecordRow> Rows { get; set; } = new();
    public decimal TotalAmount => Rows.Sum(x => x.Amount);
}

public sealed class BackupFileInfo
{
    public string Path { get; set; } = string.Empty;
    public string FileName { get; set; } = string.Empty;
    public DateTime CreatedAt { get; set; }
    public long SizeBytes { get; set; }
    public string CreatedText => FaText.Date(CreatedAt, "yyyy/MM/dd HH:mm");
    public string SizeText => SizeBytes switch
    {
        >= 1024 * 1024 => FaText.Number(SizeBytes / 1024d / 1024d, "N1") + " مگابایت",
        >= 1024 => FaText.Number(SizeBytes / 1024d, "N0") + " کیلوبایت",
        _ => FaText.Number(SizeBytes) + " بایت"
    };
}

public sealed class SearchResult
{
    public string Kind { get; set; } = string.Empty;
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Badge { get; set; } = string.Empty;
    public string? Key { get; set; }
}

public sealed class ReminderItem
{
    public string Kind { get; set; } = string.Empty;
    public int Id { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string Badge { get; set; } = string.Empty;
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
    public bool IsOverdue => DueDate.Date < DateTime.Today;
    public int DaysUntilDue => (DueDate.Date - DateTime.Today).Days;
    public string DueText => IsOverdue
        ? $"{FaText.Number((DateTime.Today - DueDate.Date).Days)} روز گذشته"
        : DaysUntilDue == 0 ? "امروز" : $"{FaText.Number(DaysUntilDue)} روز آینده";
    public string DueDateText => DueDate == DateTime.MinValue ? "" : FaText.Date(DueDate);
    public string AmountText => FaText.Number(Amount) + " ریال";
}

public sealed class ReminderSummary
{
    public List<ReminderItem> Items { get; set; } = new();
    public int OverdueCount => Items.Count(x => x.IsOverdue);
    public int DueSoonCount => Items.Count(x => !x.IsOverdue);
    public int TotalCount => Items.Count;
    public decimal TotalAmount => Items.Sum(x => x.Amount);
    public string Headline => TotalCount == 0
        ? "یادآوری فعالی وجود ندارد."
        : OverdueCount > 0
            ? $"{FaText.Number(OverdueCount)} مورد سررسید گذشته" + (DueSoonCount > 0 ? $" و {FaText.Number(DueSoonCount)} مورد نزدیک سررسید" : "")
            : $"{FaText.Number(DueSoonCount)} مورد در روزهای آینده سررسید می‌شود";
}

public sealed class BackupMaintenanceResult
{
    public bool AutoBackupCreated { get; set; }
    public string? AutoBackupPath { get; set; }
    public int PrunedCount { get; set; }
    public bool IntegrityOk { get; set; } = true;
    public string IntegrityMessage { get; set; } = "ok";
    public DateTime? LastBackupAt { get; set; }
    public int TotalBackups { get; set; }
    public string? Error { get; set; }
}

public sealed class SyncSettings
{
    public bool Enabled { get; set; }
    public string Owner { get; set; } = string.Empty;
    public string Repository { get; set; } = string.Empty;
    public string Branch { get; set; } = "main";
    public string DataPath { get; set; } = "backups/dakhl-latest.db.dkbak";
    public bool AutoPushOnExit { get; set; } = true;
    public bool AutoPullOnStartup { get; set; } = true;

    /// <summary>When true, closing the app asks before uploading changed data.</summary>
    public bool AskBeforePush { get; set; }

    /// <summary>Only kept in memory; persisted outside the database via DPAPI.</summary>
    public string Token { get; set; } = string.Empty;

    /// <summary>Passphrase used to encrypt backups before uploading them.</summary>
    public string Password { get; set; } = string.Empty;

    public bool HasToken => !string.IsNullOrWhiteSpace(Token);
    public bool HasPassword => !string.IsNullOrWhiteSpace(Password);

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Owner) &&
        !string.IsNullOrWhiteSpace(Repository) &&
        !string.IsNullOrWhiteSpace(Branch) &&
        !string.IsNullOrWhiteSpace(DataPath) &&
        HasToken &&
        HasPassword;

    public SyncSettings Clone() => (SyncSettings)MemberwiseClone();
}

/// <summary>Result of the local backup created while closing the application.</summary>
public sealed class ExitBackupInfo
{
    public string BackupPath { get; set; } = string.Empty;

    /// <summary>True when the database differs from the last successfully uploaded copy.</summary>
    public bool Changed { get; set; }
}

public sealed class SyncStatus
{
    public DateTimeOffset? LastSyncAt { get; set; }
    public string LastCommit { get; set; } = string.Empty;
    public string LastError { get; set; } = string.Empty;

    public string LastSyncText => LastSyncAt is null
        ? "هنوز همگام‌سازی انجام نشده است."
        : "آخرین همگام‌سازی: " + FaText.Date(LastSyncAt.Value.ToLocalTime().DateTime, "yyyy/MM/dd HH:mm");

    public string CommitText => string.IsNullOrWhiteSpace(LastCommit)
        ? string.Empty
        : "کامیت: " + FaText.Digits(LastCommit.Length > 7 ? LastCommit[..7] : LastCommit);
}

public sealed class ProductStatementRow
{
    public DateTime Date { get; set; }
    public string InvoiceNumber { get; set; } = string.Empty;
    public string InvoiceTypeName { get; set; } = string.Empty;
    public string? PartyName { get; set; }
    public string Description { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Discount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal Total { get; set; }
    public string StatusName { get; set; } = string.Empty;
    public bool IsSale => InvoiceTypeName is "فروش" or "برگشت از فروش";
}

public sealed class ProfitLossReport
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public decimal Revenue { get; set; }
    public decimal Expenses { get; set; }
    public decimal Profit => Revenue - Expenses;
    public List<TrialBalanceRow> RevenueAccounts { get; set; } = new();
    public List<TrialBalanceRow> ExpenseAccounts { get; set; } = new();
}

public sealed class BalanceSheetReport
{
    public DateTime AsOfDate { get; set; }
    public decimal Assets { get; set; }
    public decimal Liabilities { get; set; }
    public decimal Equity { get; set; }
    public decimal Profit { get; set; }
    public decimal LiabilitiesAndEquity => Liabilities + Equity + Profit;
    public List<TrialBalanceRow> AssetAccounts { get; set; } = new();
    public List<TrialBalanceRow> LiabilityAccounts { get; set; } = new();
    public List<TrialBalanceRow> EquityAccounts { get; set; } = new();
}

public sealed class VatReport
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public decimal OutputTax { get; set; }
    public decimal InputTax { get; set; }
    public decimal Payable => OutputTax - InputTax;
    public decimal SalesBase { get; set; }
    public decimal PurchaseBase { get; set; }
    public List<VatRow> Rows { get; set; } = new();
}

public sealed class VatRow
{
    public DateTime Date { get; set; }
    public string Number { get; set; } = string.Empty;
    public InvoiceType Type { get; set; }
    public string? PartyName { get; set; }
    public decimal BaseAmount { get; set; }
    public decimal TaxAmount { get; set; }
    public bool IsOutput => Type is InvoiceType.Sale or InvoiceType.SaleReturn;
    public bool IsReturn => Type is InvoiceType.SaleReturn or InvoiceType.PurchaseReturn;
    public decimal SignedTax => IsReturn ? -TaxAmount : TaxAmount;
    public string TypeName => Type switch
    {
        InvoiceType.Sale => "فروش",
        InvoiceType.Purchase => "خرید",
        InvoiceType.SaleReturn => "برگشت از فروش",
        InvoiceType.PurchaseReturn => "برگشت از خرید",
        _ => "-"
    };
    public string KindName => IsOutput ? "مالیات فروش (خروجی)" : "مالیات خرید (ورودی)";
    public string DateText => FaText.Date(Date);
}

public sealed class AgingReport
{
    public DateTime AsOfDate { get; set; }
    public List<AgingRow> Receivables { get; set; } = new();
    public List<AgingRow> Payables { get; set; } = new();
    public decimal ReceivableTotal => Receivables.Sum(x => x.Total);
    public decimal PayableTotal => Payables.Sum(x => x.Total);
    public decimal Net => ReceivableTotal - PayableTotal;
}

public sealed class AgingRow
{
    public int PartyId { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public decimal Current { get; set; }
    public decimal Days1To30 { get; set; }
    public decimal Days31To60 { get; set; }
    public decimal Days61To90 { get; set; }
    public decimal Over90 { get; set; }
    public decimal Total => Current + Days1To30 + Days31To60 + Days61To90 + Over90;
}

public sealed class SalesReport
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public decimal TotalSales { get; set; }
    public decimal TotalReturns { get; set; }
    public decimal NetSales => TotalSales - TotalReturns;
    public decimal TotalTax { get; set; }
    public int InvoiceCount { get; set; }
    public List<SalesReportRow> ByProduct { get; set; } = new();
    public List<SalesReportRow> ByCustomer { get; set; } = new();
}

public sealed class SalesReportRow
{
    public int Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public decimal Quantity { get; set; }
    public decimal NetAmount { get; set; }
    public decimal Tax { get; set; }
    public decimal Total => NetAmount + Tax;
}

public sealed class CashFlowReport
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public decimal Inflow { get; set; }
    public decimal Outflow { get; set; }
    public decimal Net => Inflow - Outflow;
    public List<CashFlowRow> Rows { get; set; } = new();
}

public sealed class CashFlowRow
{
    public DateTime Date { get; set; }
    public string Number { get; set; } = string.Empty;
    public bool IsInflow { get; set; }
    public string PartyName { get; set; } = string.Empty;
    public string AccountName { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal Inflow { get; set; }
    public decimal Outflow { get; set; }
    public string DateText => FaText.Date(Date);
}

public sealed class TreasuryBalances
{
    public decimal CashTotal { get; set; }
    public decimal BankTotal { get; set; }
    public decimal Total => CashTotal + BankTotal;
}

public sealed class InstallmentSummary
{
    public decimal TotalReceivable { get; set; }
    public decimal OverdueAmount { get; set; }
    public int ActivePlans { get; set; }
    public int PaidInstallments { get; set; }
    public int PendingInstallments { get; set; }
}

public sealed class ChequeSummary
{
    public int ReceivedPendingCount { get; set; }
    public decimal ReceivedPendingAmount { get; set; }
    public int IssuedPendingCount { get; set; }
    public decimal IssuedPendingAmount { get; set; }
    public int OverdueCount { get; set; }
    public decimal ClearedAmount { get; set; }
}

public sealed class GrossProfitReport
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public List<GrossProfitRow> Rows { get; set; } = new();
    public decimal TotalRevenue => Rows.Sum(x => x.Revenue);
    public decimal TotalCogs => Rows.Sum(x => x.Cogs);
    public decimal TotalProfit => Rows.Sum(x => x.GrossProfit);
}

public sealed class GrossProfitRow
{
    public int ProductId { get; set; }
    public string ProductName { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal Revenue { get; set; }
    public decimal Cogs { get; set; }
    public decimal GrossProfit => Revenue - Cogs;
    public decimal MarginPercent => Revenue == 0 ? 0 : Math.Round(GrossProfit * 100m / Revenue, 1);
}

public sealed class InvoiceProfitReport
{
    public DateTime FromDate { get; set; }
    public DateTime ToDate { get; set; }
    public List<InvoiceProfitRow> Rows { get; set; } = new();
    public decimal TotalRevenue => Rows.Sum(x => x.Revenue);
    public decimal TotalCogs => Rows.Sum(x => x.Cogs);
    public decimal TotalProfit => Rows.Sum(x => x.GrossProfit);
    public decimal MarginPercent => TotalRevenue == 0 ? 0 : Math.Round(TotalProfit * 100m / TotalRevenue, 1);
}

public sealed class InvoiceProfitRow
{
    public int InvoiceId { get; set; }
    public string Number { get; set; } = "";
    public DateTime InvoiceDate { get; set; }
    public string PartyName { get; set; } = "";
    public InvoiceType Type { get; set; }
    public decimal Revenue { get; set; }
    public decimal Cogs { get; set; }
    public decimal GrossProfit => Revenue - Cogs;
    public decimal MarginPercent => Revenue == 0 ? 0 : Math.Round(GrossProfit * 100m / Revenue, 1);
    public string TypeName => Type == InvoiceType.SaleReturn ? "برگشت از فروش" : "فروش";
    public string DateText => FaText.Date(InvoiceDate);
}