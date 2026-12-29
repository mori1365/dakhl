using Dakhl.Application;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Infrastructure;

public static class AppServices
{
    private static ServiceContainer _services = null!;

    public static event Action<string>? NavigationRequested;

    public static void Navigate(string page) => NavigationRequested?.Invoke(page);

    public static SqliteDatabase Database { get; private set; } = null!;
    public static DatabaseInitializer Initializer { get; private set; } = null!;
    public static bool DemoMode { get; private set; }

    public static IAccountService Accounts => _services.Get<IAccountService>();
    public static IPartyService Parties => _services.Get<IPartyService>();
    public static IProductService Products => _services.Get<IProductService>();
    public static IJournalService Journals => _services.Get<IJournalService>();
    public static IInvoiceService Invoices => _services.Get<IInvoiceService>();
    public static IChequeService Cheques => _services.Get<IChequeService>();
    public static IInstallmentService Installments => _services.Get<IInstallmentService>();
    public static ITreasuryService Treasury => _services.Get<ITreasuryService>();
    public static IDashboardService Dashboard => _services.Get<IDashboardService>();
    public static IRelatedService Related => _services.Get<IRelatedService>();
    public static IMaintenanceService Maintenance => _services.Get<IMaintenanceService>();
    public static ISearchService Search => _services.Get<ISearchService>();
    public static IReminderService Reminders => _services.Get<IReminderService>();
    public static IAttachmentService Attachments => _services.Get<IAttachmentService>();
    public static IAuditService Audit => _services.Get<IAuditService>();
    public static IFixedAssetService FixedAssets => _services.Get<IFixedAssetService>();
    public static IPayrollService Payroll => _services.Get<IPayrollService>();
    public static IInventoryService Inventory => _services.Get<IInventoryService>();
    public static IPurchaseOrderService PurchaseOrders => _services.Get<IPurchaseOrderService>();
    public static IRecurringInvoiceService Recurring => _services.Get<IRecurringInvoiceService>();
    public static IUserService Users => _services.Get<IUserService>();
    public static ISyncService Sync => _services.Get<ISyncService>();

    public static string DatabasePath => Database.DatabasePath;

    public static async Task InitializeAsync()
    {
        DemoMode = IsDemoRequested();
        Database = new SqliteDatabase();
        Initializer = new DatabaseInitializer(Database, DemoMode);
        await Initializer.InitializeAsync();

        var services = new ServiceContainer();
        services.AddSingleton(Database);
        services.AddSingleton(Initializer);
        services.AddSingleton<IAccountService, AccountService>();
        services.AddSingleton<IPartyService, PartyService>();
        services.AddSingleton<IProductService, ProductService>();
        services.AddSingleton<IJournalService, JournalService>();
        services.AddSingleton<IInvoiceService, InvoiceService>();
        services.AddSingleton<IChequeService, ChequeService>();
        services.AddSingleton<IInstallmentService, InstallmentService>();
        services.AddSingleton<ITreasuryService, TreasuryService>();
        services.AddSingleton<IDashboardService, DashboardService>();
        services.AddSingleton<IRelatedService, RelatedService>();
        services.AddSingleton<IMaintenanceService, MaintenanceService>();
        services.AddSingleton<ISearchService, SearchService>();
        services.AddSingleton<IReminderService, ReminderService>();
        services.AddSingleton<IAttachmentService, AttachmentService>();
        services.AddSingleton<IAuditService, AuditService>();
        services.AddSingleton<IFixedAssetService, FixedAssetService>();
        services.AddSingleton<IPayrollService, PayrollService>();
        services.AddSingleton<IInventoryService, InventoryService>();
        services.AddSingleton<IPurchaseOrderService, PurchaseOrderService>();
        services.AddSingleton<IRecurringInvoiceService, RecurringInvoiceService>();
        services.AddSingleton<IUserService, UserService>();
        services.AddSingleton<ISyncSecretStore>(new FileSyncSecretStore());
        services.AddSingleton<ISyncService, GitHubSyncService>();
        services.AddSingleton<DemoDataSeeder>();
        _services = services;

        if (DemoMode)
            await _services.Get<DemoDataSeeder>().SeedAsync();
    }

    public static async Task<string> BackupAsync() => await Initializer.BackupAsync();

    private static bool IsDemoRequested()
    {
        if (Environment.GetCommandLineArgs()
            .Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase)))
            return true;

        var value = Environment.GetEnvironmentVariable("DAKHL_DEMO");
        if (string.IsNullOrWhiteSpace(value)) return false;
        return value.Trim() switch
        {
            "1" => true,
            "true" => true,
            "yes" => true,
            _ => false
        };
    }
}
