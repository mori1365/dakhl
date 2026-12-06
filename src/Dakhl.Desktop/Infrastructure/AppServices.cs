using Dakhl.Application;
using Dakhl.Infrastructure;

namespace Dakhl.Desktop.Infrastructure;

public static class AppServices
{
    public static event Action<string>? NavigationRequested;

    public static void Navigate(string page) => NavigationRequested?.Invoke(page);

    public static SqliteDatabase Database { get; private set; } = null!;
    public static DatabaseInitializer Initializer { get; private set; } = null!;

    public static IAccountService Accounts { get; private set; } = null!;
    public static IPartyService Parties { get; private set; } = null!;
    public static IProductService Products { get; private set; } = null!;
    public static IJournalService Journals { get; private set; } = null!;
    public static IInvoiceService Invoices { get; private set; } = null!;
    public static IChequeService Cheques { get; private set; } = null!;
    public static IInstallmentService Installments { get; private set; } = null!;
    public static ITreasuryService Treasury { get; private set; } = null!;
    public static IDashboardService Dashboard { get; private set; } = null!;
    public static IRelatedService Related { get; private set; } = null!;
    public static IMaintenanceService Maintenance { get; private set; } = null!;

    public static string DatabasePath => Database.DatabasePath;

    public static async Task InitializeAsync()
    {
        Database = new SqliteDatabase();
        Initializer = new DatabaseInitializer(Database);
        await Initializer.InitializeAsync();

        Accounts = new AccountService(Database);
        Parties = new PartyService(Database);
        Products = new ProductService(Database);
        Journals = new JournalService(Database);
        Invoices = new InvoiceService(Database);
        Cheques = new ChequeService(Database);
        Installments = new InstallmentService(Database);
        Treasury = new TreasuryService(Database);
        Dashboard = new DashboardService(Database, Treasury);
        Related = new RelatedService(Database);
        Maintenance = new MaintenanceService(Database, Initializer);

        var seeder = new DemoDataSeeder(Database, Invoices, Treasury, Parties, Installments);
        await seeder.SeedAsync();
    }

    public static async Task<string> BackupAsync() => await Initializer.BackupAsync();
}
