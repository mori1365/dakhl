using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dakhl.Tests;

public sealed class ServiceIntegrationTests
{
    [Fact]
    public async Task CashInvoice_PostsBalancedLedger_AndSettlesPartyAccount()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-CUSTOMER",
            Name = "Test Customer",
            Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var revenueId = await AccountIdAsync(database, "4101");

        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Cash,
            CashboxId = cashbox.Id,
            Description = "Integration test sale",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Consulting service",
                    Quantity = 1,
                    UnitPrice = 1_000_000m,
                    TaxRate = 10,
                    AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);

        Assert.True(created.Success, created.Error);
        Assert.Equal(1_100_000m, invoice.Total);
        Assert.Equal(1_100_000m, invoice.PaidAmount);

        var stored = await invoices.GetByIdAsync(invoice.Id);
        Assert.NotNull(stored);
        Assert.Equal(InvoiceStatus.Posted, stored!.Status);
        Assert.Equal(InvoiceType.Sale, stored.Type);
        Assert.Single(stored.Lines);
        Assert.Equal(1_100_000m, stored.Total);

        // Cash is debited, revenue and tax are credited, and the receivable
        // created by the sale is fully settled by the cash movement.
        Assert.Equal(1_100_000m, await accounts.GetBalanceAsync(cashbox.GlAccountId));
        Assert.Equal(-1_000_000m, await accounts.GetBalanceAsync(revenueId));
        var taxId = await AccountIdAsync(database, "2102");
        Assert.Equal(-100_000m, await accounts.GetBalanceAsync(taxId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));

        var statement = await parties.GetStatementAsync(saved.Value, DateTime.Today.AddDays(-1), DateTime.Today);
        Assert.Equal(0m, statement.Sum(x => x.Debit - x.Credit));

        var paymentRows = await ScalarAsync(database,
            "SELECT COUNT(*) FROM invoice_cash_payments WHERE invoice_id=$id", invoice.Id);
        Assert.Equal(1L, Convert.ToInt64(paymentRows));
    }

    [Fact]
    public async Task ChequeInvoice_CreatesPendingCheque_AndShowsItInReminders()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-CHEQUE",
            Name = "Cheque Customer",
            Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var revenueId = await AccountIdAsync(database, "4101");
        var dueDate = DateTime.Today.AddDays(4);
        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Cheque,
            ChequeNumber = "CH-INTEGRATION",
            ChequeBankName = "Test Bank",
            ChequeDueDate = dueDate,
            Description = "Cheque integration test",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Equipment",
                    Quantity = 2,
                    UnitPrice = 500_000m,
                    TaxRate = 0,
                    AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);

        Assert.True(created.Success, created.Error);
        Assert.Equal(1_000_000m, invoice.Total);

        var chequeCount = await ScalarAsync(database,
            "SELECT COUNT(*) FROM cheques WHERE invoice_id=$id AND status=1",
            invoice.Id);
        Assert.Equal(1L, Convert.ToInt64(chequeCount));

        // The sale stays on the receivable account until the cheque clears.
        var receivableId = await AccountIdAsync(database, "1103");
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(receivableId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));

        var reminders = await new ReminderService(database).GetAsync(7);
        var reminder = Assert.Single(reminders.Items, x => x.Title.Contains("CH-INTEGRATION"));
        Assert.False(reminder.IsOverdue);
        Assert.Equal(1_000_000m, reminder.Amount);
    }

    [Fact]
    public async Task TreasuryExpense_PostsBalancedEntry_AndReducesCash()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var accounts = new AccountService(database);
        var treasury = new TreasuryService(database);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var expenseAccountId = await AccountIdAsync(database, "5103");

        var result = await treasury.CreateExpenseAsync(
            expenseAccountId, cashbox.Id, null, 250_000m, DateTime.Today, "Integration expense");

        Assert.True(result.Success, result.Error);
        Assert.Equal(-250_000m, await accounts.GetBalanceAsync(cashbox.GlAccountId));
        Assert.Equal(250_000m, await accounts.GetBalanceAsync(expenseAccountId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task Schema_CreatesRelationshipIndexes_AndRestoresMissingOnes()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();

        var expected = new[]
        {
            "ix_journal_lines_entry",
            "ix_journal_status_date",
            "ix_invoices_type_status_date",
            "ix_invoice_lines_product",
            "ix_cheques_party",
            "ix_cheques_invoice",
            "ix_cheques_status_due",
            "ix_installment_plans_party",
            "ix_installments_status_due",
            "ix_cash_tx_party",
            "ix_cash_tx_bank",
            "ix_cash_tx_cashbox"
        };

        var indexes = await IndexNamesAsync(database);
        foreach (var name in expected)
            Assert.Contains(name, indexes);

        // Existing databases pick the new indexes up on their next start.
        await ExecuteAsync(database, "DROP INDEX ix_journal_lines_entry;");
        await initializer.InitializeAsync();
        Assert.Contains("ix_journal_lines_entry", await IndexNamesAsync(database));
    }

    [Fact]
    public async Task StartupMigration_ClearsGeneratedPartyLinks_ButKeepsManualAndControlAccounts()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();

        await ExecuteAsync(database, """
            INSERT INTO parties(code, name, type, created_at) VALUES('MIG-PARTY', 'Migration Party', 1, '2026-01-01');
            INSERT INTO journal_entries(number, entry_date, description, source_type, status, created_at)
                VALUES('JV-AUTO-MIG', '2026-01-01', 'generated', 3, 1, '2026-01-01');
            INSERT INTO journal_entries(number, entry_date, description, source_type, status, created_at)
                VALUES('JV-MANUAL-MIG', '2026-01-01', 'manual', 1, 1, '2026-01-01');
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='110101'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 100000, 0
                FROM journal_entries WHERE number='JV-AUTO-MIG';
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='1103'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 0, 100000
                FROM journal_entries WHERE number='JV-AUTO-MIG';
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='4101'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 0, 100000
                FROM journal_entries WHERE number='JV-AUTO-MIG';
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='4101'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 0, 50000
                FROM journal_entries WHERE number='JV-MANUAL-MIG';
            DELETE FROM schema_migrations WHERE version=3;
            """);

        await initializer.InitializeAsync();

        Assert.Equal(0L, await PartyLineCountAsync(database, "JV-AUTO-MIG", "110101"));
        Assert.Equal(1L, await PartyLineCountAsync(database, "JV-AUTO-MIG", "1103"));
        Assert.Equal(0L, await PartyLineCountAsync(database, "JV-AUTO-MIG", "4101"));
        Assert.Equal(1L, await PartyLineCountAsync(database, "JV-MANUAL-MIG", "4101"));
    }

    [Fact]
    public void PersianCalendar_HandlesMonthRangesAndYearBoundaries()
    {
        // 2024-03-20 is 1 Farvardin 1403.
        Assert.Equal("1403/01/01", PersianDateUtil.Format(new DateTime(2024, 3, 20)));

        var (farvardinStart, farvardinEnd) = PersianDateUtil.MonthRange(1403, 1);
        Assert.Equal(31, (farvardinEnd - farvardinStart).Days + 1);
        Assert.Equal(1, PersianDateUtil.Day(farvardinStart));

        var (mehrStart, mehrEnd) = PersianDateUtil.MonthRange(1403, 7);
        Assert.Equal(30, (mehrEnd - mehrStart).Days + 1);

        var nextMonth = PersianDateUtil.AddMonths(farvardinStart, 1);
        Assert.Equal(2, PersianDateUtil.Month(nextMonth));
        Assert.Equal(1, PersianDateUtil.Day(nextMonth));

        var startOfMonth = PersianDateUtil.StartOfMonth(new DateTime(2024, 3, 25));
        Assert.Equal(farvardinStart, startOfMonth);
        Assert.Equal(PersianDateUtil.EndOfMonth(startOfMonth), farvardinEnd);
    }

    private static async Task<long> PartyLineCountAsync(SqliteDatabase database, string entryNumber, string accountCode)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*)
            FROM journal_lines l JOIN journal_entries e ON e.id=l.entry_id
            WHERE e.number=$number AND l.party_id IS NOT NULL
              AND l.account_id=(SELECT id FROM accounts WHERE code=$code);
            """;
        cmd.Parameters.AddWithValue("$number", entryNumber);
        cmd.Parameters.AddWithValue("$code", accountCode);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private static async Task<int> AccountIdAsync(SqliteDatabase database, string code)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM accounts WHERE code=$code";
        cmd.Parameters.AddWithValue("$code", code);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<object?> ScalarAsync(SqliteDatabase database, string sql, int id)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task<HashSet<string>> IndexNamesAsync(SqliteDatabase database)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='index' AND name LIKE 'ix_%';";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }

    private static async Task ExecuteAsync(SqliteDatabase database, string sql)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class TempDatabase : IDisposable
    {
        private readonly string _folder;
        public string Path { get; }

        public TempDatabase()
        {
            _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dakhl-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            Path = System.IO.Path.Combine(_folder, "dakhl.db");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_folder, true); } catch { }
        }
    }
}
