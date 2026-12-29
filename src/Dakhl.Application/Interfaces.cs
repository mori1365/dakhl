using Dakhl.Domain;

namespace Dakhl.Application;

public interface IDatabaseInitializer
{
    string DatabasePath { get; }
    Task InitializeAsync();
    Task<string> BackupAsync();
}

public interface IAccountService
{
    Task<List<Account>> GetAllAsync(bool includeInactive = false);
    Task<Account?> GetByIdAsync(int id);
    Task<ServiceResult<int>> SaveAsync(Account account);
    Task<ServiceResult> DeleteAsync(int id);
    Task<decimal> GetBalanceAsync(int accountId, DateTime? toDate = null);
    Task<List<LedgerRow>> GetLedgerAsync(int accountId, DateTime fromDate, DateTime toDate);
    Task<List<TrialBalanceRow>> GetTrialBalanceAsync(DateTime? toDate = null);
    Task<ProfitLossReport> GetProfitLossAsync(DateTime fromDate, DateTime toDate);
    Task<BalanceSheetReport> GetBalanceSheetAsync(DateTime asOfDate);
    Task<VatReport> GetVatReportAsync(DateTime fromDate, DateTime toDate);
    Task<AgingReport> GetAgingReportAsync(DateTime asOfDate);
    Task<SalesReport> GetSalesReportAsync(DateTime fromDate, DateTime toDate);
    Task<CashFlowReport> GetCashFlowReportAsync(DateTime fromDate, DateTime toDate);
    Task<GrossProfitReport> GetGrossProfitReportAsync(DateTime fromDate, DateTime toDate);
    Task<InvoiceProfitReport> GetInvoiceProfitReportAsync(DateTime fromDate, DateTime toDate);
    Task<ServiceResult<int>> CloseYearAsync(DateTime asOfDate);
}

public interface IPartyService
{
    Task<List<Party>> GetAllAsync(string? search = null, bool includeInactive = false);
    Task<Party?> GetByIdAsync(int id);
    Task<ServiceResult<int>> SaveAsync(Party party);
    Task<ServiceResult> DeleteAsync(int id);
    Task<List<LedgerRow>> GetStatementAsync(int partyId, DateTime fromDate, DateTime toDate);
}

public interface IProductService
{
    Task<List<Product>> GetAllAsync(string? search = null, bool includeInactive = false);
    Task<Product?> GetByIdAsync(int id);
    Task<string> GetNextCodeAsync();
    Task<ServiceResult<int>> SaveAsync(Product product);
    Task<ServiceResult> DeleteAsync(int id);
    Task<ServiceResult> SetActiveAsync(int id, bool active);
    Task<List<ProductStatementRow>> GetStatementAsync(int productId, DateTime fromDate, DateTime toDate);
}

public interface IJournalService
{
    Task<List<JournalEntry>> GetAllAsync(DateTime? fromDate = null, DateTime? toDate = null, string? search = null);
    Task<JournalEntry?> GetByIdAsync(int id);
    Task<ServiceResult<int>> CreateAsync(JournalEntry entry);
    Task<ServiceResult> ReverseAsync(int id, DateTime date);
    Task<ServiceResult> DeleteAsync(int id);
}

public interface IInvoiceService
{
    Task<List<Invoice>> GetAllAsync(InvoiceType? type = null, string? search = null);
    Task<Invoice?> GetByIdAsync(int id);
    Task<string> GetNextNumberAsync(InvoiceType type, bool proforma = false);
    Task<ServiceResult<int>> CreateAsync(Invoice invoice);
    Task<ServiceResult> UpdateAsync(Invoice invoice);
    Task<ServiceResult<int>> ConvertProformaAsync(int id);
    Task<ServiceResult> CancelAsync(int id);
    Task<ServiceResult> DeleteAsync(int id);
    Task<ServiceResult> UpdateHeaderAsync(int id, DateTime? dueDate, string? description);
}

public interface IChequeService
{
    Task<List<Cheque>> GetAllAsync(ChequeDirection? direction = null, ChequeStatus? status = null, string? search = null);
    Task<ChequeSummary> GetSummaryAsync();
    Task<ServiceResult<int>> SaveManualAsync(Cheque cheque);
    Task<ServiceResult> ClearAsync(int chequeId, int bankAccountId, DateTime date, decimal? amount = null);
    Task<ServiceResult> BounceAsync(int chequeId, string? reason = null);
    Task<ServiceResult> CancelAsync(int chequeId);
    Task<ServiceResult<int>> UpdateManualAsync(Cheque cheque);
    Task<ServiceResult> DeleteAsync(int chequeId);
}

public interface IInstallmentService
{
    Task<List<InstallmentPlan>> GetPlansAsync(string? search = null);
    Task<InstallmentPlan?> GetPlanAsync(int id);
    Task<List<Installment>> GetInstallmentsAsync(int planId);
    Task<InstallmentSummary> GetSummaryAsync();
    Task<ServiceResult> PayAsync(int installmentId, PaymentMethod method, int? cashboxId, int? bankAccountId, DateTime date, string? chequeNumber = null, string? chequeBank = null, string? chequeSerial = null);
    Task<ServiceResult> CancelPlanAsync(int planId);
    Task<ServiceResult> DeletePlanAsync(int planId);
    Task<ServiceResult> RescheduleAsync(int planId, DateTime startDate, int count);
    Task<ServiceResult<int>> CreateManualAsync(int partyId, ChequeDirection direction, decimal totalAmount, decimal downPayment, int installmentCount, DateTime startDate, string? description = null);
}

public interface ITreasuryService
{
    Task<List<BankAccount>> GetBanksAsync(bool includeInactive = false);
    Task<List<Cashbox>> GetCashboxesAsync(bool includeInactive = false);
    Task<TreasuryBalances> GetBalancesAsync();
    Task<ServiceResult<int>> SaveBankAsync(BankAccount bank);
    Task<ServiceResult<int>> SaveCashboxAsync(Cashbox cashbox);
    Task<List<CashTransaction>> GetTransactionsAsync(DateTime? fromDate = null, DateTime? toDate = null, CashTransactionType? type = null, string? search = null);
    Task<ServiceResult<int>> CreateManualAsync(CashTransaction transaction);
    Task<ServiceResult> CreateTransferAsync(int? fromCashboxId, int? fromBankId, int? toCashboxId, int? toBankId, decimal amount, DateTime date, string? description);
    Task<ServiceResult> CreateExpenseAsync(int expenseAccountId, int? cashboxId, int? bankId, decimal amount, DateTime date, string description);
    Task<ServiceResult<int>> UpdateManualAsync(CashTransaction transaction);
    Task<ServiceResult> DeleteTransactionAsync(int id);
    Task<ServiceResult> SetTransactionReconciledAsync(int transactionId, bool reconciled);
    Task<ServiceResult<BankReconcileImportResult>> ImportStatementAsync(int bankId, IReadOnlyList<BankStatementLine> lines);
    Task<ServiceResult> DeleteBankAsync(int id);
    Task<ServiceResult> DeleteCashboxAsync(int id);
}

public interface IRecurringInvoiceService
{
    Task<List<RecurringInvoice>> GetAllAsync();
    Task<RecurringInvoice?> GetByIdAsync(int id);
    Task<ServiceResult<int>> CreateFromInvoiceAsync(int invoiceId, int intervalMonths = 1, DateTime? firstDate = null);
    Task<ServiceResult> SaveAsync(RecurringInvoice template);
    Task<ServiceResult> SetActiveAsync(int id, bool active);
    Task<ServiceResult> DeleteAsync(int id);
    Task<ServiceResult<int>> RunDueAsync(DateTime? asOf = null);
}

public interface IUserService
{
    Task<List<AppUser>> GetAllAsync();
    Task<List<AppUser>> GetActiveAsync();
    Task<AppUser?> GetByIdAsync(int id);
    Task<ServiceResult<int>> SaveAsync(AppUser user, string? newPin = null);
    Task<ServiceResult> SetPinAsync(int userId, string? newPin);
    Task<ServiceResult> DeleteAsync(int id);
    Task<ServiceResult> SetActiveAsync(int id, bool active);
    Task<ServiceResult<AppUser>> AuthenticateAsync(int userId, string? pin);
    Task<AppUser> EnsureDefaultAdminAsync();
}

public interface IDashboardService
{
    Task<DashboardData> GetAsync();
}

public interface IRelatedService
{
    Task<RelatedRecordsResult> GetAsync(string kind, int id);
}

public interface ISearchService
{
    Task<List<SearchResult>> SearchAsync(string term, int limit = 8, CancellationToken ct = default);
}

public interface IReminderService
{
    Task<ReminderSummary> GetAsync(int upcomingDays = 7, CancellationToken ct = default);
}

public interface IMaintenanceService
{
    string BackupFolderPath { get; }
    Task<Dictionary<string, string>> GetSettingsAsync();
    Task SaveSettingsAsync(IReadOnlyDictionary<string, string> settings);
    Task<List<BackupFileInfo>> GetBackupsAsync();
    Task<string> CreateBackupAsync(string prefix = "manual");
    Task<ServiceResult<string>> RestoreAsync(string backupPath);
    Task<ServiceResult<string>> ResetAllAsync();
    Task<BackupMaintenanceResult> RunStartupMaintenanceAsync();
    Task<ServiceResult> CheckIntegrityAsync();
    int PruneBackups(int keep);
}

public interface ISyncService
{
    Task<SyncSettings> GetSettingsAsync();
    Task<ServiceResult> SaveSettingsAsync(SyncSettings settings);
    Task<SyncStatus> GetStatusAsync();
    Task<ServiceResult> TestConnectionAsync(SyncSettings settings);
    Task<ServiceResult<string>> PushAsync(string prefix = "sync", bool force = false);
    Task<ServiceResult<string>> PullAsync(bool force = false);
    Task<ServiceResult> SyncOnStartupAsync();
    Task<ServiceResult<ExitBackupInfo>> CreateExitBackupAsync();
    Task<ServiceResult> OnExitAsync(string? preparedBackupPath = null, bool upload = true);
}

public interface IAttachmentService
{
    Task<List<Attachment>> GetAsync(string ownerType, int ownerId);
    Task<ServiceResult<int>> AddAsync(string ownerType, int ownerId, string sourcePath);
    Task<ServiceResult> DeleteAsync(int id);
}

public interface IAuditService
{
    Task LogAsync(string action, string entityType, int? entityId, string description);
    Task<List<AuditEntry>> GetAsync(DateTime? fromDate = null, DateTime? toDate = null,
        string? search = null, int limit = 500);
}

public interface IFixedAssetService
{
    Task<List<FixedAsset>> GetAllAsync(string? search = null, bool includeInactive = false);
    Task<FixedAsset?> GetByIdAsync(int id);
    Task<string> GetNextCodeAsync();
    Task<ServiceResult<int>> SaveAsync(FixedAsset asset);
    Task<ServiceResult> DeleteAsync(int id);
    Task<ServiceResult<decimal>> RunDepreciationAsync(DateTime periodDate);
    Task<ServiceResult> DisposeAsync(int id, DateTime disposalDate, decimal proceeds);
}

public interface IPayrollService
{
    Task<List<PayrollEntry>> GetAllAsync(DateTime? fromDate = null, DateTime? toDate = null, string? search = null);
    Task<ServiceResult<int>> SaveAsync(PayrollEntry entry);
    Task<ServiceResult> DeleteAsync(int id);
}

public interface IInventoryService
{
    Task<List<Product>> GetStockAsync(string? search = null, bool includeZero = false, bool includeInactive = false,
        int? warehouseId = null);
    Task<List<InventoryMovement>> GetMovementsAsync(int? productId = null, DateTime? fromDate = null,
        DateTime? toDate = null, string? search = null, int limit = 500, int? warehouseId = null);
    Task<decimal> GetStockQuantityAsync(int productId);
    Task<decimal> GetWarehouseStockQuantityAsync(int productId, int? warehouseId = null);
    Task<List<Warehouse>> GetWarehousesAsync(bool includeInactive = false);
    Task<ServiceResult<int>> SaveWarehouseAsync(Warehouse warehouse);
    Task<ServiceResult> DeleteWarehouseAsync(int id);
    Task<ServiceResult> TransferAsync(int productId, int fromWarehouseId, int toWarehouseId, decimal quantity,
        DateTime date, string? description = null);
    Task<ServiceResult> AdjustAsync(int productId, decimal countedQuantity, DateTime date, string? reason,
        int? warehouseId = null, string? serialNumber = null, DateTime? expiryDate = null);
}


public interface IPurchaseOrderService
{
    Task<List<PurchaseOrder>> GetAllAsync(string? search = null);
    Task<PurchaseOrder?> GetByIdAsync(int id);
    Task<ServiceResult<int>> SaveAsync(PurchaseOrder order);
    Task<ServiceResult> ReceiveAsync(int orderId, DateTime date, int? warehouseId = null);
    Task<ServiceResult> CancelAsync(int orderId);
}
