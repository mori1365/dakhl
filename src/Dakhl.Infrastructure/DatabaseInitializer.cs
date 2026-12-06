using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private const int CurrentSchemaVersion = 3;

    private static readonly Dictionary<string, string[]> MoneyColumns = new(StringComparer.OrdinalIgnoreCase)
    {
        ["journal_lines"] = ["debit", "credit"],
        ["invoices"] =
        [
            "subtotal", "discount_total", "tax_amount", "total", "paid_amount", "down_payment",
            "cash_amount", "cheque_amount", "installment_amount"
        ],
        ["invoice_lines"] = ["unit_price", "discount"],
        ["invoice_cash_payments"] = ["amount"],
        ["banks"] = ["opening_balance"],
        ["cashboxes"] = ["opening_balance"],
        ["parties"] = ["credit_limit", "opening_balance"],
        ["products"] = ["sale_price", "purchase_price"],
        ["cheques"] = ["amount"],
        ["installment_plans"] = ["total_amount", "down_payment", "financed_amount"],
        ["installments"] = ["amount", "paid_amount"],
        ["cash_transactions"] = ["amount"]
    };

    private readonly SqliteDatabase _database;
    private readonly bool _seedDemoData;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string DatabasePath => _database.DatabasePath;

    public DatabaseInitializer(SqliteDatabase database, bool seedDemoData = false)
    {
        _database = database;
        _seedDemoData = seedDemoData;
    }

    public async Task InitializeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await using var connection = await _database.OpenAsync();
            await ApplySchemaAsync(connection);
            await SeedFoundationAsync(connection, _seedDemoData);
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<string> BackupAsync() => BackupAsync("dakhl-backup");

    public async Task<string> BackupAsync(string prefix)
    {
        var folder = StoragePaths.BackupFolder;
        Directory.CreateDirectory(folder);
        var target = Path.Combine(folder, $"{prefix}-{DateTime.Now:yyyyMMdd-HHmmss-fff}.db");
        await using var source = await _database.OpenAsync();
        await using (var destination = new SqliteConnection(new SqliteConnectionStringBuilder
                     {
                         DataSource = target,
                         Pooling = false
                     }.ToString()))
        {
            await destination.OpenAsync();
            source.BackupDatabase(destination);
            await using var journal = destination.CreateCommand();
            journal.CommandText = "PRAGMA journal_mode=DELETE;";
            await journal.ExecuteNonQueryAsync();
        }
        try { if (File.Exists(target + "-wal")) File.Delete(target + "-wal"); } catch { }
        try { if (File.Exists(target + "-shm")) File.Delete(target + "-shm"); } catch { }
        return target;
    }

    private static async Task ApplySchemaAsync(SqliteConnection connection)
    {
        await ExecuteAsync(connection, "PRAGMA journal_mode = WAL;");
        await ExecuteAsync(connection, """
            CREATE TABLE IF NOT EXISTS schema_migrations(
                version INTEGER PRIMARY KEY,
                applied_at TEXT NOT NULL
            );
            """);
        await ExecuteAsync(connection, Schema);

        await EnsureColumnAsync(connection, "invoice_lines", "product_id", "INTEGER NULL");
        await EnsureColumnAsync(connection, "invoices", "cash_amount", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(connection, "invoices", "cheque_amount", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(connection, "invoices", "installment_amount", "INTEGER NOT NULL DEFAULT 0");
        await EnsureColumnAsync(connection, "cheques", "deposit_bank_account_id", "INTEGER NULL");
        await EnsureColumnAsync(connection, "cheques", "settlement_journal_id", "INTEGER NULL");
        await EnsureColumnAsync(connection, "invoices", "deposit_bank_account_id", "INTEGER NULL");

        // Version 2: monetary columns moved from REAL (Rial) to INTEGER (Rial x 100).
        if (await NeedsMoneyMigrationAsync(connection))
            await MigrateMoneyToIntegerAsync(connection);

        // Version 3: generated entries keep party links only on control accounts,
        // so customer/supplier statements and balances are not inflated by the
        // cash, revenue or expense legs of the same journal entry.
        if (!await MigrationAppliedAsync(connection, 3))
            await NormalizeGeneratedPartyLinksAsync(connection);

        for (var version = 1; version <= CurrentSchemaVersion; version++)
            await RecordMigrationAsync(connection, version);
        await ExecuteAsync(connection, $"PRAGMA user_version = {CurrentSchemaVersion};");
    }

    private static async Task NormalizeGeneratedPartyLinksAsync(SqliteConnection connection)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = """
            UPDATE journal_lines
            SET party_id = NULL
            WHERE party_id IS NOT NULL
              AND account_id NOT IN (SELECT id FROM accounts WHERE code IN ('1103', '2101'))
              AND entry_id IN (SELECT id FROM journal_entries WHERE source_type <> 1);
            """;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<bool> NeedsMoneyMigrationAsync(SqliteConnection connection)
    {
        foreach (var (table, moneyColumns) in MoneyColumns)
        {
            var types = await ColumnTypesAsync(connection, null, table);
            foreach (var column in moneyColumns)
                if (types.TryGetValue(column, out var type) &&
                    type.Contains("REAL", StringComparison.OrdinalIgnoreCase))
                    return true;
        }
        return false;
    }

    private static async Task MigrateMoneyToIntegerAsync(SqliteConnection connection)
    {
        var tables = new List<string>();
        foreach (var table in MoneyColumns.Keys)
            if (await TableExistsAsync(connection, table))
                tables.Add(table);

        await ExecuteAsync(connection, "PRAGMA foreign_keys = OFF;");
        await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync();
        try
        {
            foreach (var table in tables)
                await ExecuteTableAsync(connection, tx, $"ALTER TABLE \"{table}\" RENAME TO \"legacy_{table}\";");

            // Named indexes stay attached to the renamed tables; drop them so the new
            // schema can recreate indexes under their original names.
            var indexNames = new List<string>();
            var indexes = connection.CreateCommand();
            indexes.Transaction = tx;
            indexes.CommandText = """
                SELECT name FROM sqlite_master
                WHERE type='index' AND sql IS NOT NULL AND tbl_name LIKE 'legacy\_%' ESCAPE '\';
                """;
            await using (var r = await indexes.ExecuteReaderAsync())
                while (await r.ReadAsync()) indexNames.Add(r.GetString(0));
            foreach (var name in indexNames)
                await ExecuteTableAsync(connection, tx, $"DROP INDEX IF EXISTS \"{name}\";");

            await ExecuteTableAsync(connection, tx, Schema);

            foreach (var table in tables)
                await CopyMoneyTableAsync(connection, tx, table);
            foreach (var table in tables)
                await ExecuteTableAsync(connection, tx, $"DROP TABLE IF EXISTS \"legacy_{table}\";");
            await tx.CommitAsync();
        }
        catch
        {
            await tx.RollbackAsync();
            throw;
        }
        finally
        {
            await ExecuteAsync(connection, "PRAGMA foreign_keys = ON;");
        }
    }

    private static async Task CopyMoneyTableAsync(SqliteConnection connection, SqliteTransaction tx, string table)
    {
        var targetColumns = await ColumnsAsync(connection, tx, table);
        var sourceColumns = await ColumnTypesAsync(connection, tx, "legacy_" + table);
        var money = MoneyColumns[table].ToHashSet(StringComparer.OrdinalIgnoreCase);

        var common = targetColumns.Where(sourceColumns.ContainsKey).ToList();
        if (common.Count == 0) return;

        var insertColumns = string.Join(", ", common.Select(c => $"\"{c}\""));
        var selectColumns = string.Join(", ", common.Select(c =>
        {
            var isLegacyReal = sourceColumns[c].Contains("REAL", StringComparison.OrdinalIgnoreCase);
            return money.Contains(c) && isLegacyReal
                ? $"CAST(ROUND(IFNULL(\"{c}\", 0) * 100) AS INTEGER)"
                : $"\"{c}\"";
        }));

        await ExecuteTableAsync(connection, tx,
            $"INSERT INTO \"{table}\" ({insertColumns}) SELECT {selectColumns} FROM \"legacy_{table}\";");
    }

    private static async Task<HashSet<string>> ColumnsAsync(SqliteConnection connection, SqliteTransaction tx, string table)
        => (await ColumnTypesAsync(connection, tx, table)).Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);

    private static async Task<Dictionary<string, string>> ColumnTypesAsync(SqliteConnection connection,
        SqliteTransaction? tx, string table)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var exists = await TableExistsAsync(connection, table, tx);
        if (!exists) return result;

        var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result[r.GetString(1)] = r.IsDBNull(2) ? "" : r.GetString(2);
        return result;
    }

    private static async Task<bool> TableExistsAsync(SqliteConnection connection, string table, SqliteTransaction? tx = null)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name;";
        cmd.Parameters.AddWithValue("$name", table);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    private static async Task RecordMigrationAsync(SqliteConnection connection, int version)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = """
            INSERT OR IGNORE INTO schema_migrations(version, applied_at) VALUES($version, $applied);
            """;
        cmd.Parameters.AddWithValue("$version", version);
        cmd.Parameters.AddWithValue("$applied", SqliteRead.Iso(DateTime.Now));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<bool> MigrationAppliedAsync(SqliteConnection connection, int version)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM schema_migrations WHERE version=$version;";
        cmd.Parameters.AddWithValue("$version", version);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync()) > 0;
    }

    private static async Task SeedFoundationAsync(SqliteConnection connection, bool seedDemoData)
    {
        var count = Convert.ToInt32(await ScalarAsync(connection, "SELECT COUNT(*) FROM accounts"));
        if (count == 0)
        {
            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync();
            await SeedAccountsAsync(connection, tx);
            if (seedDemoData)
            {
                await SeedBanksAndCashboxesAsync(connection, tx);
                await SeedPartiesAsync(connection, tx);
                await SeedOpeningEntryAsync(connection, tx);
            }
            else
            {
                await SeedDefaultCashboxAsync(connection, tx);
            }
            await tx.CommitAsync();
        }

        await SetSettingAsync(connection, "app_name", "دخل — سامانه حسابداری");
        await SetSettingAsync(connection, "schema_version", "5");
        await SetSettingAsync(connection, "vat_rate", "10");

        if (seedDemoData)
            await SeedProductsAsync(connection);
    }

    private static async Task SeedDefaultCashboxAsync(SqliteConnection connection, SqliteTransaction tx)
    {
        var parentId = Convert.ToInt32(await ScalarAsync(connection, "SELECT id FROM accounts WHERE code='1101'", tx));
        var parentLevel = Convert.ToInt32(await ScalarAsync(connection, "SELECT level FROM accounts WHERE code='1101'", tx));

        var account = connection.CreateCommand();
        account.Transaction = tx;
        account.CommandText = """
            INSERT INTO accounts(code, name, type, parent_id, level, is_postable, is_active, created_at)
            VALUES('110101', 'صندوق اصلی', 1, $parent, $level, 1, 1, $created);
            SELECT last_insert_rowid();
            """;
        account.Parameters.AddWithValue("$parent", parentId);
        account.Parameters.AddWithValue("$level", parentLevel + 1);
        account.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        var glAccountId = Convert.ToInt32(await account.ExecuteScalarAsync());

        await InsertCashboxAsync(connection, tx, "صندوق اصلی", null, glAccountId, 0m);
    }

    private static async Task SeedProductsAsync(SqliteConnection connection)
    {
        var seeded = await ScalarAsync(connection, "SELECT value FROM app_settings WHERE key='products_seeded'");
        if (seeded is not null) return;

        var count = Convert.ToInt32(await ScalarAsync(connection, "SELECT COUNT(*) FROM products"));
        if (count == 0)
        {
            var salesAccount = await ScalarAsync(connection, "SELECT id FROM accounts WHERE code='4101'");
            var purchaseAccount = await ScalarAsync(connection, "SELECT id FROM accounts WHERE code='5101'");
            int? salesId = salesAccount is null ? null : Convert.ToInt32(salesAccount);
            int? purchaseId = purchaseAccount is null ? null : Convert.ToInt32(purchaseAccount);

            var items = new (string Code, string Name, string Unit, string Category, decimal Sale, decimal Purchase, double Tax, int Service)[]
            {
                ("P-1001", "لپ‌تاپ اداری", "دستگاه", "تجهیزات رایانه", 52_000_000m, 46_000_000m, 10, 0),
                ("P-1002", "مانیتور ۲۴ اینچ", "دستگاه", "تجهیزات رایانه", 9_500_000m, 8_100_000m, 10, 0),
                ("P-1003", "پرینتر لیزری", "دستگاه", "تجهیزات اداری", 18_000_000m, 15_500_000m, 10, 0),
                ("P-1004", "هارد اکسترنال یک ترابایت", "عدد", "لوازم جانبی", 4_200_000m, 3_600_000m, 10, 0),
                ("S-2001", "خدمات نصب و راه‌اندازی", "ساعت", "خدمات فنی", 2_500_000m, 0m, 10, 1),
                ("S-2002", "پشتیبانی ماهانه", "ماه", "خدمات فنی", 6_000_000m, 0m, 10, 1)
            };

            await using var tx = (SqliteTransaction)await connection.BeginTransactionAsync();
            foreach (var item in items)
            {
                var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = """
                    INSERT INTO products(code, name, unit, category, sale_price, purchase_price, tax_rate,
                        is_service, is_active, sales_account_id, purchase_account_id, created_at)
                    VALUES($code, $name, $unit, $category, $sale, $purchase, $tax, $service, 1, $sales, $purchaseAccount, $created);
                    """;
                cmd.Parameters.AddWithValue("$code", item.Code);
                cmd.Parameters.AddWithValue("$name", item.Name);
                cmd.Parameters.AddWithValue("$unit", item.Unit);
                cmd.Parameters.AddWithValue("$category", item.Category);
                cmd.Parameters.AddWithValue("$sale", Money.Param(item.Sale));
                cmd.Parameters.AddWithValue("$purchase", Money.Param(item.Purchase));
                cmd.Parameters.AddWithValue("$tax", item.Tax);
                cmd.Parameters.AddWithValue("$service", item.Service);
                cmd.Parameters.AddWithValue("$sales", (object?)salesId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$purchaseAccount", (object?)purchaseId ?? DBNull.Value);
                cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
                await cmd.ExecuteNonQueryAsync();
            }
            await tx.CommitAsync();
        }

        await SetSettingAsync(connection, "products_seeded", "1");
    }

    private static async Task EnsureColumnAsync(SqliteConnection connection, string table, string column, string definition)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({table})";
        var exists = false;
        await using (var reader = await cmd.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
            {
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
        }
        if (exists) return;

        var alter = connection.CreateCommand();
        alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition}";
        await alter.ExecuteNonQueryAsync();
    }

    private static async Task SeedAccountsAsync(SqliteConnection connection, SqliteTransaction tx)
    {
        async Task AddAsync(string code, string name, AccountType type, string? parentCode, bool postable, string? description = null)
        {
            int? parentId = null;
            var level = 1;
            if (parentCode is not null)
            {
                var parent = await ScalarAsync(connection, "SELECT id FROM accounts WHERE code=$c", tx, ("$c", parentCode));
                parentId = parent is null ? null : Convert.ToInt32(parent);
                var parentLevel = await ScalarAsync(connection, "SELECT level FROM accounts WHERE code=$c", tx, ("$c", parentCode));
                level = parentLevel is null ? 2 : Convert.ToInt32(parentLevel) + 1;
            }

            var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO accounts(code, name, type, parent_id, level, is_postable, is_active, description, created_at)
                VALUES($code, $name, $type, $parent, $level, $postable, 1, $desc, $created);
                """;
            cmd.Parameters.AddWithValue("$code", code);
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$type", (int)type);
            cmd.Parameters.AddWithValue("$parent", (object?)parentId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$level", level);
            cmd.Parameters.AddWithValue("$postable", postable ? 1 : 0);
            cmd.Parameters.AddWithValue("$desc", (object?)description ?? DBNull.Value);
            cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            await cmd.ExecuteNonQueryAsync();
        }

        await AddAsync("1000", "دارایی‌ها", AccountType.Asset, null, false);
        await AddAsync("1100", "دارایی‌های جاری", AccountType.Asset, "1000", false);
        await AddAsync("1101", "صندوق‌ها", AccountType.Asset, "1100", false);
        await AddAsync("1102", "بانک‌ها", AccountType.Asset, "1100", false);
        await AddAsync("1103", "حساب‌های دریافتنی", AccountType.Asset, "1100", true, "مطالبات از مشتریان");
        await AddAsync("1104", "موجودی کالا", AccountType.Asset, "1100", true);
        await AddAsync("1105", "پیش‌پرداخت‌ها", AccountType.Asset, "1100", true);
        await AddAsync("1106", "مالیات بر ارزش افزوده خرید", AccountType.Asset, "1100", true);
        await AddAsync("1200", "دارایی‌های ثابت", AccountType.Asset, "1000", false);
        await AddAsync("1201", "تجهیزات و اموال", AccountType.Asset, "1200", true);
        await AddAsync("2000", "بدهی‌ها", AccountType.Liability, null, false);
        await AddAsync("2100", "بدهی‌های جاری", AccountType.Liability, "2000", false);
        await AddAsync("2101", "حساب‌های پرداختنی", AccountType.Liability, "2100", true, "بدهی به تامین‌کنندگان");
        await AddAsync("2102", "مالیات بر ارزش افزوده فروش", AccountType.Liability, "2100", true);
        await AddAsync("2103", "حقوق و دستمزد پرداختنی", AccountType.Liability, "2100", true);
        await AddAsync("2104", "اسناد پرداختنی", AccountType.Liability, "2100", true);
        await AddAsync("3000", "سرمایه", AccountType.Equity, null, false);
        await AddAsync("3101", "سرمایه اولیه", AccountType.Equity, "3000", true);
        await AddAsync("3102", "سود و زیان انباشته", AccountType.Equity, "3000", true);
        await AddAsync("4000", "درآمدها", AccountType.Revenue, null, false);
        await AddAsync("4101", "فروش کالا و خدمات", AccountType.Revenue, "4000", true);
        await AddAsync("4102", "برگشت از فروش", AccountType.Revenue, "4000", true);
        await AddAsync("4103", "درآمد خدمات", AccountType.Revenue, "4000", true);
        await AddAsync("4104", "سایر درآمدها", AccountType.Revenue, "4000", true);
        await AddAsync("5000", "هزینه‌ها", AccountType.Expense, null, false);
        await AddAsync("5101", "بهای تمام شده کالای فروش رفته", AccountType.Expense, "5000", true);
        await AddAsync("5102", "هزینه خرید", AccountType.Expense, "5000", true);
        await AddAsync("5103", "اجاره", AccountType.Expense, "5000", true);
        await AddAsync("5104", "حقوق و دستمزد", AccountType.Expense, "5000", true);
        await AddAsync("5105", "آب، برق و گاز", AccountType.Expense, "5000", true);
        await AddAsync("5106", "بازاریابی و تبلیغات", AccountType.Expense, "5000", true);
        await AddAsync("5107", "ملزومات اداری", AccountType.Expense, "5000", true);
        await AddAsync("5108", "استهلاک", AccountType.Expense, "5000", true);
        await AddAsync("5109", "کارمزد بانکی", AccountType.Expense, "5000", true);
        await AddAsync("5110", "سایر هزینه‌ها", AccountType.Expense, "5000", true);
    }

    private static async Task SeedBanksAndCashboxesAsync(SqliteConnection connection, SqliteTransaction tx)
    {
        async Task<int> AddAccount(string code, string name, string parentCode)
        {
            var parentId = Convert.ToInt32(await ScalarAsync(connection, "SELECT id FROM accounts WHERE code=$c", tx, ("$c", parentCode)));
            var parentLevel = Convert.ToInt32(await ScalarAsync(connection, "SELECT level FROM accounts WHERE code=$c", tx, ("$c", parentCode)));
            var cmd = connection.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO accounts(code, name, type, parent_id, level, is_postable, is_active, created_at)
                VALUES($code, $name, 1, $parent, $level, 1, 1, $created);
                SELECT last_insert_rowid();
                """;
            cmd.Parameters.AddWithValue("$code", code);
            cmd.Parameters.AddWithValue("$name", name);
            cmd.Parameters.AddWithValue("$parent", parentId);
            cmd.Parameters.AddWithValue("$level", parentLevel + 1);
            cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            return Convert.ToInt32(await cmd.ExecuteScalarAsync());
        }

        var mellatGl = await AddAccount("110201", "بانک ملت — حساب جاری", "1102");
        var pasargadGl = await AddAccount("110202", "بانک پاسارگاد — حساب جاری", "1102");
        var cashSalesGl = await AddAccount("110101", "صندوق فروش", "1101");
        var cashMainGl = await AddAccount("110102", "صندوق اصلی", "1101");

        await InsertBankAsync(connection, tx, "حساب جاری ملت", "بانک ملت", "1234567890", "شعبه مرکزی", "IR620170000000123456789001", mellatGl, 150_000_000m);
        await InsertBankAsync(connection, tx, "حساب جاری پاسارگاد", "بانک پاسارگاد", "9876543210", "شعبه ونک", "IR980570000000987654321002", pasargadGl, 40_000_000m);
        await InsertCashboxAsync(connection, tx, "صندوق فروش", "سرکار خانم رضایی", cashSalesGl, 15_000_000m);
        await InsertCashboxAsync(connection, tx, "صندوق اصلی", "آقای کریمی", cashMainGl, 5_000_000m);
    }

    private static async Task InsertBankAsync(SqliteConnection c, SqliteTransaction tx, string name, string bank,
        string account, string branch, string iban, int gl, decimal opening)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO banks(name, bank_name, account_number, branch, iban, gl_account_id, opening_balance, is_active, notes, created_at)
            VALUES($name, $bank, $account, $branch, $iban, $gl, $opening, 1, NULL, $created);
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$bank", bank);
        cmd.Parameters.AddWithValue("$account", account);
        cmd.Parameters.AddWithValue("$branch", branch);
        cmd.Parameters.AddWithValue("$iban", iban);
        cmd.Parameters.AddWithValue("$gl", gl);
        cmd.Parameters.AddWithValue("$opening", Money.Param(opening));
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task InsertCashboxAsync(SqliteConnection c, SqliteTransaction tx, string name,
        string? responsible, int gl, decimal opening)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cashboxes(name, responsible, gl_account_id, opening_balance, is_active, notes, created_at)
            VALUES($name, $responsible, $gl, $opening, 1, NULL, $created);
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$responsible", (object?)responsible ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$gl", gl);
        cmd.Parameters.AddWithValue("$opening", Money.Param(opening));
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SeedPartiesAsync(SqliteConnection c, SqliteTransaction tx)
    {
        await InsertPartyAsync(c, tx, "C-1001", "شرکت پارس تجارت", PartyType.Both, "14001234567", "021-88776655", "09121234567", "تهران، خیابان ولیعصر، پلاک ۱۲۴", 500_000_000m);
        await InsertPartyAsync(c, tx, "C-1002", "فروشگاه آرمان", PartyType.Customer, "14009876543", "021-66554433", "09351112233", "تهران، بازار بزرگ، پلاک ۸", 200_000_000m);
        await InsertPartyAsync(c, tx, "S-2001", "نیرو پخش پیشرو", PartyType.Supplier, "14007654321", "021-33445566", "09127778899", "کرج، شهرک صنعتی بهارستان", 0m);
        await InsertPartyAsync(c, tx, "C-1003", "خانم سارا محمدی", PartyType.Customer, "0071234567", null, "09121239876", "تهران، سعادت‌آباد، بلوار دریا", 100_000_000m);
        await InsertPartyAsync(c, tx, "E-3001", "آقای امیر کریمی", PartyType.Employee, "0061234567", null, "09123334455", "تهران، شهرک غرب", 0m);
    }

    private static async Task InsertPartyAsync(SqliteConnection c, SqliteTransaction tx, string code, string name,
        PartyType type, string? nationalId, string? phone, string? mobile, string? address, decimal credit)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO parties(code, name, type, national_id, economic_code, phone, mobile, email, address, postal_code,
                credit_limit, opening_balance, is_active, notes, created_at)
            VALUES($code, $name, $type, $national, NULL, $phone, $mobile, NULL, $address, NULL, $credit, 0, 1, NULL, $created);
            """;
        cmd.Parameters.AddWithValue("$code", code);
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$type", (int)type);
        cmd.Parameters.AddWithValue("$national", (object?)nationalId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$phone", (object?)phone ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mobile", (object?)mobile ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$address", (object?)address ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$credit", Money.Param(credit));
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task SeedOpeningEntryAsync(SqliteConnection c, SqliteTransaction tx)
    {
        var lines = new[]
        {
            new LedgerLineData(await AccountIdAsync(c, tx, "110201"), 150_000_000m, 0m, Description: "مانده اولیه بانک ملت"),
            new LedgerLineData(await AccountIdAsync(c, tx, "110202"), 40_000_000m, 0m, Description: "مانده اولیه بانک پاسارگاد"),
            new LedgerLineData(await AccountIdAsync(c, tx, "110101"), 15_000_000m, 0m, Description: "مانده اولیه صندوق فروش"),
            new LedgerLineData(await AccountIdAsync(c, tx, "110102"), 5_000_000m, 0m, Description: "مانده اولیه صندوق اصلی"),
            new LedgerLineData(await AccountIdAsync(c, tx, "3101"), 0m, 210_000_000m, Description: "سرمایه اولیه مالک")
        };
        await LedgerWriter.PostAsync(c, tx, DateTime.Today.AddMonths(-2), "ثبت مانده‌های اولیه و سرمایه آغازین",
            JournalSource.Opening, null, lines, await NumberSequence.NextAsync(c, tx, NumberSequence.YearPrefix("JV", DateTime.Today.AddMonths(-2)), 5));
    }

    private static async Task<int> AccountIdAsync(SqliteConnection c, SqliteTransaction tx, string code)
        => Convert.ToInt32(await ScalarAsync(c, "SELECT id FROM accounts WHERE code=$c", tx, ("$c", code)));

    private static async Task SetSettingAsync(SqliteConnection c, string key, string value)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_settings(key, value) VALUES($k, $v)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value;
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<object?> ScalarAsync(SqliteConnection c, string sql, SqliteTransaction? tx = null,
        params (string Name, object Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var parameter in parameters)
            cmd.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task ExecuteAsync(SqliteConnection c, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task ExecuteTableAsync(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS app_settings(
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS document_sequences(
            prefix TEXT PRIMARY KEY,
            next_value INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS accounts(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            type INTEGER NOT NULL,
            parent_id INTEGER NULL REFERENCES accounts(id),
            level INTEGER NOT NULL DEFAULT 1,
            is_postable INTEGER NOT NULL DEFAULT 1,
            is_active INTEGER NOT NULL DEFAULT 1,
            description TEXT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_accounts_parent ON accounts(parent_id);

        CREATE TABLE IF NOT EXISTS parties(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            type INTEGER NOT NULL,
            national_id TEXT NULL,
            economic_code TEXT NULL,
            phone TEXT NULL,
            mobile TEXT NULL,
            email TEXT NULL,
            address TEXT NULL,
            postal_code TEXT NULL,
            credit_limit INTEGER NOT NULL DEFAULT 0,
            opening_balance INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            notes TEXT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_parties_name ON parties(name);

        CREATE TABLE IF NOT EXISTS products(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE,
            name TEXT NOT NULL,
            unit TEXT NULL,
            category TEXT NULL,
            barcode TEXT NULL,
            sale_price INTEGER NOT NULL DEFAULT 0,
            purchase_price INTEGER NOT NULL DEFAULT 0,
            tax_rate REAL NOT NULL DEFAULT 0,
            is_service INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            sales_account_id INTEGER NULL REFERENCES accounts(id),
            purchase_account_id INTEGER NULL REFERENCES accounts(id),
            notes TEXT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_products_code ON products(code);
        CREATE INDEX IF NOT EXISTS ix_products_name ON products(name);

        CREATE TABLE IF NOT EXISTS journal_entries(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            entry_date TEXT NOT NULL,
            description TEXT NOT NULL,
            source_type INTEGER NOT NULL DEFAULT 1,
            source_id INTEGER NULL,
            status INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL,
            posted_at TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_journal_date ON journal_entries(entry_date);
        CREATE INDEX IF NOT EXISTS ix_journal_source ON journal_entries(source_type, source_id);
        CREATE INDEX IF NOT EXISTS ix_journal_status_date ON journal_entries(status, entry_date);

        CREATE TABLE IF NOT EXISTS journal_lines(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            entry_id INTEGER NOT NULL REFERENCES journal_entries(id) ON DELETE CASCADE,
            account_id INTEGER NOT NULL REFERENCES accounts(id),
            party_id INTEGER NULL REFERENCES parties(id),
            debit INTEGER NOT NULL DEFAULT 0,
            credit INTEGER NOT NULL DEFAULT 0,
            description TEXT NULL,
            cheque_id INTEGER NULL,
            installment_id INTEGER NULL,
            invoice_id INTEGER NULL
        );
        CREATE INDEX IF NOT EXISTS ix_journal_lines_account ON journal_lines(account_id);
        CREATE INDEX IF NOT EXISTS ix_journal_lines_party ON journal_lines(party_id);
        CREATE INDEX IF NOT EXISTS ix_journal_lines_invoice ON journal_lines(invoice_id);
        CREATE INDEX IF NOT EXISTS ix_journal_lines_entry ON journal_lines(entry_id);

        CREATE TABLE IF NOT EXISTS invoices(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            invoice_type INTEGER NOT NULL,
            invoice_date TEXT NOT NULL,
            due_date TEXT NULL,
            party_id INTEGER NOT NULL REFERENCES parties(id),
            payment_type INTEGER NOT NULL,
            cashbox_id INTEGER NULL,
            bank_account_id INTEGER NULL,
            description TEXT NULL,
            subtotal INTEGER NOT NULL DEFAULT 0,
            discount_total INTEGER NOT NULL DEFAULT 0,
            tax_amount INTEGER NOT NULL DEFAULT 0,
            total INTEGER NOT NULL DEFAULT 0,
            paid_amount INTEGER NOT NULL DEFAULT 0,
            status INTEGER NOT NULL DEFAULT 1,
            journal_entry_id INTEGER NULL,
            cheque_number TEXT NULL,
            cheque_serial TEXT NULL,
            cheque_bank_name TEXT NULL,
            cheque_account_number TEXT NULL,
            cheque_due_date TEXT NULL,
            deposit_bank_account_id INTEGER NULL,
            installment_count INTEGER NOT NULL DEFAULT 0,
            first_installment_date TEXT NULL,
            down_payment INTEGER NOT NULL DEFAULT 0,
            down_payment_cashbox_id INTEGER NULL,
            down_payment_bank_account_id INTEGER NULL,
            cash_amount INTEGER NOT NULL DEFAULT 0,
            cheque_amount INTEGER NOT NULL DEFAULT 0,
            installment_amount INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_invoices_date ON invoices(invoice_date);
        CREATE INDEX IF NOT EXISTS ix_invoices_party ON invoices(party_id);
        CREATE INDEX IF NOT EXISTS ix_invoices_type_status_date ON invoices(invoice_type, status, invoice_date);

        CREATE TABLE IF NOT EXISTS invoice_lines(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            invoice_id INTEGER NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
            product_id INTEGER NULL REFERENCES products(id),
            description TEXT NOT NULL,
            quantity REAL NOT NULL,
            unit_price INTEGER NOT NULL,
            discount INTEGER NOT NULL DEFAULT 0,
            tax_rate REAL NOT NULL DEFAULT 0,
            account_id INTEGER NOT NULL REFERENCES accounts(id)
        );
        CREATE INDEX IF NOT EXISTS ix_invoice_lines_invoice ON invoice_lines(invoice_id);
        CREATE INDEX IF NOT EXISTS ix_invoice_lines_product ON invoice_lines(product_id);

        CREATE TABLE IF NOT EXISTS invoice_cash_payments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            invoice_id INTEGER NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
            amount INTEGER NOT NULL DEFAULT 0,
            cashbox_id INTEGER NULL REFERENCES cashboxes(id),
            bank_account_id INTEGER NULL REFERENCES banks(id),
            description TEXT NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_invoice_cash_payments_invoice ON invoice_cash_payments(invoice_id);

        CREATE TABLE IF NOT EXISTS banks(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            bank_name TEXT NOT NULL,
            account_number TEXT NULL,
            branch TEXT NULL,
            iban TEXT NULL,
            gl_account_id INTEGER NOT NULL REFERENCES accounts(id),
            opening_balance INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            notes TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS cashboxes(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            responsible TEXT NULL,
            gl_account_id INTEGER NOT NULL REFERENCES accounts(id),
            opening_balance INTEGER NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            notes TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS cheques(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL,
            serial TEXT NULL,
            direction INTEGER NOT NULL,
            status INTEGER NOT NULL DEFAULT 1,
            party_id INTEGER NULL REFERENCES parties(id),
            bank_name TEXT NULL,
            account_number TEXT NULL,
            amount INTEGER NOT NULL,
            issue_date TEXT NOT NULL,
            due_date TEXT NOT NULL,
            invoice_id INTEGER NULL REFERENCES invoices(id),
            installment_id INTEGER NULL,
            bank_account_id INTEGER NULL REFERENCES banks(id),
            description TEXT NULL,
            journal_entry_id INTEGER NULL,
            settlement_journal_id INTEGER NULL,
            created_at TEXT NOT NULL,
            settled_at TEXT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_cheques_due ON cheques(due_date);
        CREATE INDEX IF NOT EXISTS ix_cheques_status ON cheques(status);
        CREATE INDEX IF NOT EXISTS ix_cheques_status_due ON cheques(status, due_date);
        CREATE INDEX IF NOT EXISTS ix_cheques_party ON cheques(party_id);
        CREATE INDEX IF NOT EXISTS ix_cheques_invoice ON cheques(invoice_id);

        CREATE TABLE IF NOT EXISTS installment_plans(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            invoice_id INTEGER NOT NULL REFERENCES invoices(id),
            party_id INTEGER NOT NULL REFERENCES parties(id),
            direction INTEGER NOT NULL,
            total_amount INTEGER NOT NULL,
            down_payment INTEGER NOT NULL DEFAULT 0,
            financed_amount INTEGER NOT NULL,
            installment_count INTEGER NOT NULL,
            start_date TEXT NOT NULL,
            status INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_installment_plans_party ON installment_plans(party_id);

        CREATE TABLE IF NOT EXISTS installments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            plan_id INTEGER NOT NULL REFERENCES installment_plans(id) ON DELETE CASCADE,
            sequence INTEGER NOT NULL,
            due_date TEXT NOT NULL,
            amount INTEGER NOT NULL,
            paid_amount INTEGER NOT NULL DEFAULT 0,
            status INTEGER NOT NULL DEFAULT 1,
            paid_date TEXT NULL,
            cheque_id INTEGER NULL,
            journal_entry_id INTEGER NULL
        );
        CREATE INDEX IF NOT EXISTS ix_installments_due ON installments(due_date);
        CREATE INDEX IF NOT EXISTS ix_installments_plan ON installments(plan_id);
        CREATE INDEX IF NOT EXISTS ix_installments_status_due ON installments(status, due_date);

        CREATE TABLE IF NOT EXISTS cash_transactions(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            tx_date TEXT NOT NULL,
            type INTEGER NOT NULL,
            method INTEGER NOT NULL,
            party_id INTEGER NULL REFERENCES parties(id),
            invoice_id INTEGER NULL REFERENCES invoices(id),
            cheque_id INTEGER NULL REFERENCES cheques(id),
            installment_id INTEGER NULL REFERENCES installments(id),
            cashbox_id INTEGER NULL REFERENCES cashboxes(id),
            bank_id INTEGER NULL REFERENCES banks(id),
            counter_cashbox_id INTEGER NULL REFERENCES cashboxes(id),
            counter_bank_id INTEGER NULL REFERENCES banks(id),
            amount INTEGER NOT NULL,
            description TEXT NULL,
            reference TEXT NULL,
            journal_entry_id INTEGER NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_cash_tx_date ON cash_transactions(tx_date);
        CREATE INDEX IF NOT EXISTS ix_cash_tx_type ON cash_transactions(type);
        CREATE INDEX IF NOT EXISTS ix_cash_tx_party ON cash_transactions(party_id);
        CREATE INDEX IF NOT EXISTS ix_cash_tx_bank ON cash_transactions(bank_id);
        CREATE INDEX IF NOT EXISTS ix_cash_tx_cashbox ON cash_transactions(cashbox_id);
        """;
}
