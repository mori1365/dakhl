using Dakhl.Application;
using System.Globalization;

namespace Dakhl.Infrastructure;

public sealed class DatabaseInitializer : IDatabaseInitializer
{
    private readonly SqliteDatabase _database;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string DatabasePath => _database.DatabasePath;

    public DatabaseInitializer(SqliteDatabase database) => _database = database;

    public async Task InitializeAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await using var connection = await _database.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = Schema;
            await command.ExecuteNonQueryAsync();
            await SeedFoundationAsync(connection);
            await EnsureColumnAsync(connection, "invoice_lines", "product_id", "INTEGER NULL");
            await EnsureColumnAsync(connection, "invoices", "cash_amount", "REAL NOT NULL DEFAULT 0");
            await EnsureColumnAsync(connection, "invoices", "cheque_amount", "REAL NOT NULL DEFAULT 0");
            await EnsureColumnAsync(connection, "invoices", "installment_amount", "REAL NOT NULL DEFAULT 0");
            await EnsureColumnAsync(connection, "cheques", "deposit_bank_account_id", "INTEGER NULL");
            await EnsureColumnAsync(connection, "cheques", "settlement_journal_id", "INTEGER NULL");
            await EnsureColumnAsync(connection, "invoices", "deposit_bank_account_id", "INTEGER NULL");
        }
        finally
        {
            _gate.Release();
        }
    }

    public Task<string> BackupAsync() => BackupAsync("dakhl-backup");

    public async Task<string> BackupAsync(string prefix)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dakhl", "backups");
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

    private static async Task SeedFoundationAsync(SqliteConnection connection)
    {
        var count = Convert.ToInt32(await ScalarAsync(connection, "SELECT COUNT(*) FROM accounts"));
        if (count == 0)
        {
            await using var tx = await connection.BeginTransactionAsync();
            await SeedAccountsAsync(connection, (SqliteTransaction)tx);
            await SeedBanksAndCashboxesAsync(connection, (SqliteTransaction)tx);
            await SeedPartiesAsync(connection, (SqliteTransaction)tx);
            await SeedOpeningEntryAsync(connection, (SqliteTransaction)tx);
            await tx.CommitAsync();
        }

        await SetSettingAsync(connection, "app_name", "دخل — سامانه حسابداری");
        await SetSettingAsync(connection, "schema_version", "4");
        await SetSettingAsync(connection, "vat_rate", "10");
        await SeedProductsAsync(connection);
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

            var items = new (string Code, string Name, string Unit, string Category, double Sale, double Purchase, double Tax, int Service)[]
            {
                ("P-1001", "لپ‌تاپ اداری", "دستگاه", "تجهیزات رایانه", 52_000_000, 46_000_000, 10, 0),
                ("P-1002", "مانیتور ۲۴ اینچ", "دستگاه", "تجهیزات رایانه", 9_500_000, 8_100_000, 10, 0),
                ("P-1003", "پرینتر لیزری", "دستگاه", "تجهیزات اداری", 18_000_000, 15_500_000, 10, 0),
                ("P-1004", "هارد اکسترنال یک ترابایت", "عدد", "لوازم جانبی", 4_200_000, 3_600_000, 10, 0),
                ("S-2001", "خدمات نصب و راه‌اندازی", "ساعت", "خدمات فنی", 2_500_000, 0, 10, 1),
                ("S-2002", "پشتیبانی ماهانه", "ماه", "خدمات فنی", 6_000_000, 0, 10, 1)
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
                cmd.Parameters.AddWithValue("$sale", item.Sale);
                cmd.Parameters.AddWithValue("$purchase", item.Purchase);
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
        cmd.Parameters.AddWithValue("$opening", (double)opening);
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task InsertCashboxAsync(SqliteConnection c, SqliteTransaction tx, string name,
        string responsible, int gl, decimal opening)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cashboxes(name, responsible, gl_account_id, opening_balance, is_active, notes, created_at)
            VALUES($name, $responsible, $gl, $opening, 1, NULL, $created);
            """;
        cmd.Parameters.AddWithValue("$name", name);
        cmd.Parameters.AddWithValue("$responsible", responsible);
        cmd.Parameters.AddWithValue("$gl", gl);
        cmd.Parameters.AddWithValue("$opening", (double)opening);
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
        cmd.Parameters.AddWithValue("$credit", (double)credit);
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

    private const string Schema = """
        PRAGMA journal_mode = WAL;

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
            credit_limit REAL NOT NULL DEFAULT 0,
            opening_balance REAL NOT NULL DEFAULT 0,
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
            sale_price REAL NOT NULL DEFAULT 0,
            purchase_price REAL NOT NULL DEFAULT 0,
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

        CREATE TABLE IF NOT EXISTS journal_lines(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            entry_id INTEGER NOT NULL REFERENCES journal_entries(id) ON DELETE CASCADE,
            account_id INTEGER NOT NULL REFERENCES accounts(id),
            party_id INTEGER NULL REFERENCES parties(id),
            debit REAL NOT NULL DEFAULT 0,
            credit REAL NOT NULL DEFAULT 0,
            description TEXT NULL,
            cheque_id INTEGER NULL,
            installment_id INTEGER NULL,
            invoice_id INTEGER NULL
        );
        CREATE INDEX IF NOT EXISTS ix_journal_lines_account ON journal_lines(account_id);
        CREATE INDEX IF NOT EXISTS ix_journal_lines_party ON journal_lines(party_id);
        CREATE INDEX IF NOT EXISTS ix_journal_lines_invoice ON journal_lines(invoice_id);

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
            subtotal REAL NOT NULL DEFAULT 0,
            discount_total REAL NOT NULL DEFAULT 0,
            tax_amount REAL NOT NULL DEFAULT 0,
            total REAL NOT NULL DEFAULT 0,
            paid_amount REAL NOT NULL DEFAULT 0,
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
            down_payment REAL NOT NULL DEFAULT 0,
            down_payment_cashbox_id INTEGER NULL,
            down_payment_bank_account_id INTEGER NULL,
            cash_amount REAL NOT NULL DEFAULT 0,
            cheque_amount REAL NOT NULL DEFAULT 0,
            installment_amount REAL NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_invoices_date ON invoices(invoice_date);
        CREATE INDEX IF NOT EXISTS ix_invoices_party ON invoices(party_id);

        CREATE TABLE IF NOT EXISTS invoice_lines(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            invoice_id INTEGER NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
            product_id INTEGER NULL REFERENCES products(id),
            description TEXT NOT NULL,
            quantity REAL NOT NULL,
            unit_price REAL NOT NULL,
            discount REAL NOT NULL DEFAULT 0,
            tax_rate REAL NOT NULL DEFAULT 0,
            account_id INTEGER NOT NULL REFERENCES accounts(id)
        );
        CREATE INDEX IF NOT EXISTS ix_invoice_lines_invoice ON invoice_lines(invoice_id);

        CREATE TABLE IF NOT EXISTS invoice_cash_payments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            invoice_id INTEGER NOT NULL REFERENCES invoices(id) ON DELETE CASCADE,
            amount REAL NOT NULL DEFAULT 0,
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
            opening_balance REAL NOT NULL DEFAULT 0,
            is_active INTEGER NOT NULL DEFAULT 1,
            notes TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS cashboxes(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            name TEXT NOT NULL,
            responsible TEXT NULL,
            gl_account_id INTEGER NOT NULL REFERENCES accounts(id),
            opening_balance REAL NOT NULL DEFAULT 0,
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
            amount REAL NOT NULL,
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

        CREATE TABLE IF NOT EXISTS installment_plans(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            number TEXT NOT NULL UNIQUE,
            invoice_id INTEGER NOT NULL REFERENCES invoices(id),
            party_id INTEGER NOT NULL REFERENCES parties(id),
            direction INTEGER NOT NULL,
            total_amount REAL NOT NULL,
            down_payment REAL NOT NULL DEFAULT 0,
            financed_amount REAL NOT NULL,
            installment_count INTEGER NOT NULL,
            start_date TEXT NOT NULL,
            status INTEGER NOT NULL DEFAULT 1,
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS installments(
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            plan_id INTEGER NOT NULL REFERENCES installment_plans(id) ON DELETE CASCADE,
            sequence INTEGER NOT NULL,
            due_date TEXT NOT NULL,
            amount REAL NOT NULL,
            paid_amount REAL NOT NULL DEFAULT 0,
            status INTEGER NOT NULL DEFAULT 1,
            paid_date TEXT NULL,
            cheque_id INTEGER NULL,
            journal_entry_id INTEGER NULL
        );
        CREATE INDEX IF NOT EXISTS ix_installments_due ON installments(due_date);
        CREATE INDEX IF NOT EXISTS ix_installments_plan ON installments(plan_id);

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
            amount REAL NOT NULL,
            description TEXT NULL,
            reference TEXT NULL,
            journal_entry_id INTEGER NULL,
            created_at TEXT NOT NULL
        );
        CREATE INDEX IF NOT EXISTS ix_cash_tx_date ON cash_transactions(tx_date);
        CREATE INDEX IF NOT EXISTS ix_cash_tx_type ON cash_transactions(type);
        """;
}
