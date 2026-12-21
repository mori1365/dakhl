using Dakhl.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dakhl.Tests;

public sealed class DatabaseTests
{
    [Fact]
    public async Task FreshDatabase_UsesIntegerMoney_AndSeedsNoDemoRecords()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        await using var connection = await database.OpenAsync();
        Assert.Equal("INTEGER", await ColumnTypeAsync(connection, "journal_lines", "debit"));
        Assert.Equal("INTEGER", await ColumnTypeAsync(connection, "journal_lines", "credit"));
        Assert.Equal("INTEGER", await ColumnTypeAsync(connection, "invoices", "total"));
        Assert.Equal("INTEGER", await ColumnTypeAsync(connection, "invoice_lines", "unit_price"));
        Assert.Equal("REAL", await ColumnTypeAsync(connection, "invoice_lines", "quantity"));
        Assert.Equal("REAL", await ColumnTypeAsync(connection, "invoice_lines", "tax_rate"));

        Assert.True(await CountAsync(connection, "accounts") > 0);
        Assert.Equal(0, await CountAsync(connection, "parties"));
        Assert.Equal(0, await CountAsync(connection, "invoices"));
        Assert.Equal(0, await CountAsync(connection, "products"));

        // A zero-balance cashbox is the only operational default in production.
        Assert.Equal(1, await CountAsync(connection, "cashboxes"));
        Assert.Equal(0m, Money.FromScalar(await ScalarAsync(connection, "SELECT opening_balance FROM cashboxes LIMIT 1")));

        Assert.Equal(11, await MigrationCountAsync(connection));
        Assert.Equal("TEXT", await ColumnTypeAsync(connection, "banks", "bank_code"));
        Assert.Equal("REAL", await ColumnTypeAsync(connection, "products", "stock_quantity"));
        Assert.Equal("INTEGER", await ColumnTypeAsync(connection, "products", "average_cost"));
        Assert.Equal(0, await CountAsync(connection, "inventory_movements"));
        Assert.Equal("INTEGER", await ColumnTypeAsync(connection, "inventory_movements", "unit_cost"));
    }

    [Fact]
    public async Task DemoDatabase_SeedsSampleFoundationData()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: true).InitializeAsync();

        await using var connection = await database.OpenAsync();
        Assert.Equal(5, await CountAsync(connection, "parties"));
        Assert.Equal(6, await CountAsync(connection, "products"));
        Assert.Equal(2, await CountAsync(connection, "banks"));
        Assert.Equal(2, await CountAsync(connection, "cashboxes"));

        var opening = await ScalarAsync(connection,
            "SELECT opening_balance FROM banks WHERE bank_name='بانک ملت' LIMIT 1");
        Assert.Equal(150_000_000m, Money.FromScalar(opening));
    }

    [Fact]
    public async Task LegacyRealMoney_IsConvertedToIntegerMinorUnits()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        await using (var connection = await database.OpenAsync())
        {
            await ExecuteAsync(connection, "PRAGMA foreign_keys=OFF;");
            var entryId = await InsertJournalEntryAsync(connection);
            var accountId = Convert.ToInt64(await ScalarAsync(connection,
                "SELECT id FROM accounts WHERE code='110101' LIMIT 1"));

            await ExecuteAsync(connection, """
                CREATE TABLE journal_lines_legacy(
                    id INTEGER PRIMARY KEY AUTOINCREMENT,
                    entry_id INTEGER NOT NULL,
                    account_id INTEGER NOT NULL,
                    party_id INTEGER NULL,
                    debit REAL NOT NULL DEFAULT 0,
                    credit REAL NOT NULL DEFAULT 0,
                    description TEXT NULL,
                    cheque_id INTEGER NULL,
                    installment_id INTEGER NULL,
                    invoice_id INTEGER NULL
                );
                DROP TABLE journal_lines;
                ALTER TABLE journal_lines_legacy RENAME TO journal_lines;
                """);

            var insert = connection.CreateCommand();
            insert.CommandText = """
                INSERT INTO journal_lines(entry_id, account_id, debit, credit, description)
                VALUES($entry, $account, 1234.56, 0, 'legacy row');
                """;
            insert.Parameters.AddWithValue("$entry", entryId);
            insert.Parameters.AddWithValue("$account", accountId);
            await insert.ExecuteNonQueryAsync();
        }

        // Re-open through the initializer exactly like a normal app start.
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        await using var reopened = await database.OpenAsync();
        Assert.Equal("INTEGER", await ColumnTypeAsync(reopened, "journal_lines", "debit"));
        Assert.Equal(1, await CountAsync(reopened, "journal_lines"));

        var stored = await ScalarAsync(reopened, "SELECT debit FROM journal_lines LIMIT 1");
        Assert.IsType<long>(stored);
        Assert.Equal(123456L, Convert.ToInt64(stored));
        Assert.Equal(1234.56m, Money.FromScalar(stored));

        var credit = await ScalarAsync(reopened, "SELECT credit FROM journal_lines LIMIT 1");
        Assert.Equal(0m, Money.FromScalar(credit));

        // Non-money columns are untouched by the conversion.
        Assert.Equal(1, await CountAsync(reopened, "journal_entries"));
    }

    private static async Task<long> InsertJournalEntryAsync(SqliteConnection connection)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT INTO journal_entries(number, entry_date, description, source_type, status, created_at)
            VALUES('JV-TEST-1', '2025-01-01', 'test', 1, 1, '2025-01-01 00:00:00');
            SELECT last_insert_rowid();
            """;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private static async Task<string> ColumnTypeAsync(SqliteConnection connection, string table, string column)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
            if (string.Equals(r.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                return r.GetString(2);
        return "";
    }

    private static async Task<int> CountAsync(SqliteConnection connection, string table)
        => Convert.ToInt32(await ScalarAsync(connection, $"SELECT COUNT(*) FROM {table};"));

    private static async Task<int> MigrationCountAsync(SqliteConnection connection)
        => Convert.ToInt32(await ScalarAsync(connection, "SELECT COUNT(*) FROM schema_migrations;"));

    private static async Task<object?> ScalarAsync(SqliteConnection connection, string sql)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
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
