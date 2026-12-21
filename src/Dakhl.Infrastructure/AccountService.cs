using Dakhl.Application;
using System.Globalization;

namespace Dakhl.Infrastructure;

public sealed class AccountService : IAccountService
{
    private readonly SqliteDatabase _database;

    public AccountService(SqliteDatabase database) => _database = database;

    public async Task<List<Account>> GetAllAsync(bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT a.*,
                   COALESCE((SELECT SUM(l.debit - l.credit) FROM journal_lines l
                             JOIN journal_entries e ON e.id = l.entry_id
                             WHERE l.account_id = a.id AND e.status IN (1,2)), 0) AS balance
            FROM accounts a
            {(includeInactive ? "" : "WHERE a.is_active = 1")}
            ORDER BY a.code;
            """;
        var result = new List<Account>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) result.Add(Mappers.Account(r));
        return result;
    }

    public async Task<Account?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.*,
                   COALESCE((SELECT SUM(l.debit - l.credit) FROM journal_lines l
                             JOIN journal_entries e ON e.id = l.entry_id
                             WHERE l.account_id = a.id AND e.status IN (1,2)), 0) AS balance
            FROM accounts a WHERE a.id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        return await r.ReadAsync() ? Mappers.Account(r) : null;
    }

    public async Task<ServiceResult<int>> SaveAsync(Account account)
    {
        if (!AccessSession.Can(Permission.ManageAccounting)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(account.Code)) return ServiceResult<int>.Fail("کد حساب الزامی است.");
        if (string.IsNullOrWhiteSpace(account.Name)) return ServiceResult<int>.Fail("نام حساب الزامی است.");
        account.Code = account.Code.Trim();
        account.Name = account.Name.Trim();

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var duplicate = c.CreateCommand();
        duplicate.Transaction = tx;
        duplicate.CommandText = "SELECT COUNT(*) FROM accounts WHERE code = $code AND id <> $id";
        duplicate.Parameters.AddWithValue("$code", account.Code);
        duplicate.Parameters.AddWithValue("$id", account.Id);
        if (Convert.ToInt32(await duplicate.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail("کد حساب تکراری است.");

        if (account.ParentId is not null)
        {
            var parent = c.CreateCommand();
            parent.Transaction = tx;
            parent.CommandText = "SELECT level FROM accounts WHERE id = $id";
            parent.Parameters.AddWithValue("$id", account.ParentId);
            var parentLevel = await parent.ExecuteScalarAsync();
            if (parentLevel is null) return ServiceResult<int>.Fail("حساب والد یافت نشد.");
            account.Level = Convert.ToInt32(parentLevel) + 1;
        }
        else account.Level = 1;

        if (account.Id == 0)
        {
            var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO accounts(code, name, type, parent_id, level, is_postable, is_active, description, created_at)
                VALUES($code, $name, $type, $parent, $level, $postable, $active, $desc, $created);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$code", account.Code);
            insert.Parameters.AddWithValue("$name", account.Name);
            insert.Parameters.AddWithValue("$type", (int)account.Type);
            insert.Parameters.AddWithValue("$parent", (object?)account.ParentId ?? DBNull.Value);
            insert.Parameters.AddWithValue("$level", account.Level);
            insert.Parameters.AddWithValue("$postable", account.IsPostable ? 1 : 0);
            insert.Parameters.AddWithValue("$active", account.IsActive ? 1 : 0);
            insert.Parameters.AddWithValue("$desc", (object?)account.Description ?? DBNull.Value);
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            account.Id = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }
        else
        {
            var used = c.CreateCommand();
            used.Transaction = tx;
            used.CommandText = "SELECT COUNT(*) FROM journal_lines WHERE account_id = $id";
            used.Parameters.AddWithValue("$id", account.Id);
            var hasLines = Convert.ToInt32(await used.ExecuteScalarAsync()) > 0;

            if (hasLines && !account.IsActive)
            {
                // inactive is allowed, but type changes would corrupt reports
            }

            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE accounts SET code=$code, name=$name, type=$type, parent_id=$parent, level=$level,
                    is_postable=$postable, is_active=$active, description=$desc WHERE id=$id;
                """;
            update.Parameters.AddWithValue("$code", account.Code);
            update.Parameters.AddWithValue("$name", account.Name);
            update.Parameters.AddWithValue("$type", (int)account.Type);
            update.Parameters.AddWithValue("$parent", (object?)account.ParentId ?? DBNull.Value);
            update.Parameters.AddWithValue("$level", account.Level);
            update.Parameters.AddWithValue("$postable", account.IsPostable ? 1 : 0);
            update.Parameters.AddWithValue("$active", account.IsActive ? 1 : 0);
            update.Parameters.AddWithValue("$desc", (object?)account.Description ?? DBNull.Value);
            update.Parameters.AddWithValue("$id", account.Id);
            await update.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(account.Id);
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageAccounting)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var used = c.CreateCommand();
        used.CommandText = """
            SELECT (SELECT COUNT(*) FROM accounts WHERE parent_id=$id)
                 + (SELECT COUNT(*) FROM journal_lines WHERE account_id=$id)
                 + (SELECT COUNT(*) FROM banks WHERE gl_account_id=$id)
                 + (SELECT COUNT(*) FROM cashboxes WHERE gl_account_id=$id);
            """;
        used.Parameters.AddWithValue("$id", id);
        if (Convert.ToInt32(await used.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این حساب دارای زیرحساب، گردش یا حساب بانکی/صندوق مرتبط است و قابل حذف نیست.");

        var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM accounts WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync() == 0
            ? ServiceResult.Fail("حساب یافت نشد.")
            : ServiceResult.Ok();
    }

    public async Task<decimal> GetBalanceAsync(int accountId, DateTime? toDate = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT COALESCE(SUM(l.debit - l.credit), 0)
            FROM journal_lines l JOIN journal_entries e ON e.id = l.entry_id
            WHERE l.account_id = $id AND e.status IN (1,2)
              AND ($to IS NULL OR date(e.entry_date) <= date($to));
            """;
        cmd.Parameters.AddWithValue("$id", accountId);
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        return Money.FromScalar(await cmd.ExecuteScalarAsync());
    }

    public async Task<List<LedgerRow>> GetLedgerAsync(int accountId, DateTime fromDate, DateTime toDate)
    {
        await using var c = await _database.OpenAsync();
        var openingCmd = c.CreateCommand();
        openingCmd.CommandText = """
            SELECT COALESCE(SUM(l.debit - l.credit), 0)
            FROM journal_lines l JOIN journal_entries e ON e.id = l.entry_id
            WHERE l.account_id = $id AND e.status IN (1,2) AND date(e.entry_date) < date($from);
            """;
        openingCmd.Parameters.AddWithValue("$id", accountId);
        openingCmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        var running = Money.FromScalar(await openingCmd.ExecuteScalarAsync());

        var rows = new List<LedgerRow>();
        if (running != 0)
            rows.Add(new LedgerRow
            {
                Date = fromDate,
                EntryNumber = "—",
                Description = "مانده ابتدای دوره",
                Balance = running
            });

        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT e.entry_date, e.number, COALESCE(l.description, e.description) AS description,
                   p.name AS party_name, l.debit, l.credit
            FROM journal_lines l
            JOIN journal_entries e ON e.id = l.entry_id
            LEFT JOIN parties p ON p.id = l.party_id
            WHERE l.account_id = $id AND e.status IN (1,2)
              AND date(e.entry_date) BETWEEN date($from) AND date($to)
            ORDER BY e.entry_date, e.id, l.id;
            """;
        cmd.Parameters.AddWithValue("$id", accountId);
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var debit = SqliteRead.Money(r, "debit");
            var credit = SqliteRead.Money(r, "credit");
            running += debit - credit;
            rows.Add(new LedgerRow
            {
                Date = SqliteRead.Date(r, "entry_date"),
                EntryNumber = SqliteRead.Str(r, "number", ""),
                Description = SqliteRead.Str(r, "description", ""),
                PartyName = SqliteRead.Str(r, "party_name"),
                Debit = debit,
                Credit = credit,
                Balance = running
            });
        }
        return rows;
    }

    public async Task<List<TrialBalanceRow>> GetTrialBalanceAsync(DateTime? toDate = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.id, a.code, a.name, a.type,
                   COALESCE(SUM(CASE WHEN e.id IS NULL THEN 0 ELSE l.debit END), 0) AS debit,
                   COALESCE(SUM(CASE WHEN e.id IS NULL THEN 0 ELSE l.credit END), 0) AS credit
            FROM accounts a
            LEFT JOIN journal_lines l ON l.account_id = a.id
            LEFT JOIN journal_entries e ON e.id = l.entry_id AND e.status IN (1,2)
                AND ($to IS NULL OR date(e.entry_date) <= date($to))
            WHERE a.is_postable = 1
            GROUP BY a.id, a.code, a.name, a.type
            HAVING COALESCE(SUM(CASE WHEN e.id IS NULL THEN 0 ELSE l.debit END), 0) <> 0
                OR COALESCE(SUM(CASE WHEN e.id IS NULL THEN 0 ELSE l.credit END), 0) <> 0
            ORDER BY a.code;
            """;
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        var list = new List<TrialBalanceRow>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            list.Add(new TrialBalanceRow
            {
                AccountId = SqliteRead.Int(r, "id"),
                Code = SqliteRead.Str(r, "code", ""),
                Name = SqliteRead.Str(r, "name", ""),
                Type = (AccountType)SqliteRead.Int(r, "type"),
                Debit = SqliteRead.Money(r, "debit"),
                Credit = SqliteRead.Money(r, "credit")
            });
        }
        return list;
    }

    public async Task<ProfitLossReport> GetProfitLossAsync(DateTime fromDate, DateTime toDate)
    {
        var revenue = new List<TrialBalanceRow>();
        var expenses = new List<TrialBalanceRow>();

        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.id, a.code, a.name, a.type,
                   COALESCE(SUM(l.debit), 0) AS debit,
                   COALESCE(SUM(l.credit), 0) AS credit
            FROM journal_lines l
            JOIN journal_entries e ON e.id = l.entry_id
            JOIN accounts a ON a.id = l.account_id
            WHERE e.status IN (1,2) AND a.is_postable = 1
              AND e.source_type <> 7
              AND date(e.entry_date) BETWEEN date($from) AND date($to)
            GROUP BY a.id, a.code, a.name, a.type
            HAVING COALESCE(SUM(l.debit), 0) <> 0 OR COALESCE(SUM(l.credit), 0) <> 0
            ORDER BY a.code;
            """;
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var type = (AccountType)SqliteRead.Int(r, "type");
            if (type is not (AccountType.Revenue or AccountType.Expense)) continue;
            var row = new TrialBalanceRow
            {
                AccountId = SqliteRead.Int(r, "id"),
                Code = SqliteRead.Str(r, "code", ""),
                Name = SqliteRead.Str(r, "name", ""),
                Type = type,
                Debit = SqliteRead.Money(r, "debit"),
                Credit = SqliteRead.Money(r, "credit")
            };
            if (type == AccountType.Revenue) revenue.Add(row);
            else expenses.Add(row);
        }

        return new ProfitLossReport
        {
            FromDate = fromDate,
            ToDate = toDate,
            Revenue = revenue.Sum(x => x.Credit - x.Debit),
            Expenses = expenses.Sum(x => x.Debit - x.Credit),
            RevenueAccounts = revenue,
            ExpenseAccounts = expenses
        };
    }

    public async Task<BalanceSheetReport> GetBalanceSheetAsync(DateTime asOfDate)
    {
        var trial = await GetTrialBalanceAsync(asOfDate);
        var report = new BalanceSheetReport { AsOfDate = asOfDate };
        foreach (var row in trial)
        {
            switch (row.Type)
            {
                case AccountType.Asset:
                    report.AssetAccounts.Add(row);
                    report.Assets += row.Debit - row.Credit;
                    break;
                case AccountType.Liability:
                    report.LiabilityAccounts.Add(row);
                    report.Liabilities += row.Credit - row.Debit;
                    break;
                case AccountType.Equity:
                    report.EquityAccounts.Add(row);
                    report.Equity += row.Credit - row.Debit;
                    break;
                case AccountType.Revenue:
                    report.Profit += row.Credit - row.Debit;
                    break;
                case AccountType.Expense:
                    report.Profit -= row.Debit - row.Credit;
                    break;
            }
        }
        report.Profit = Math.Round(report.Profit, 2);
        report.Assets = Math.Round(report.Assets, 2);
        report.Liabilities = Math.Round(report.Liabilities, 2);
        report.Equity = Math.Round(report.Equity, 2);
        return report;
    }

    public async Task<VatReport> GetVatReportAsync(DateTime fromDate, DateTime toDate)
    {
        var report = new VatReport { FromDate = fromDate, ToDate = toDate };
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.invoice_date, i.number, i.invoice_type, i.subtotal, i.discount_total, i.tax_amount,
                   p.name AS party_name
            FROM invoices i
            LEFT JOIN parties p ON p.id = i.party_id
            WHERE i.status = 1
              AND COALESCE(i.tax_amount, 0) <> 0
              AND date(i.invoice_date) BETWEEN date($from) AND date($to)
            ORDER BY i.invoice_date, i.id;
            """;
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
            var subtotal = SqliteRead.Money(r, "subtotal");
            var discount = SqliteRead.Money(r, "discount_total");
            var tax = SqliteRead.Money(r, "tax_amount");
            var row = new VatRow
            {
                Date = SqliteRead.Date(r, "invoice_date"),
                Number = SqliteRead.Str(r, "number", ""),
                Type = type,
                PartyName = SqliteRead.Str(r, "party_name"),
                BaseAmount = subtotal - discount,
                TaxAmount = tax
            };
            report.Rows.Add(row);

            if (row.IsOutput)
            {
                report.OutputTax += row.SignedTax;
                report.SalesBase += row.IsReturn ? -row.BaseAmount : row.BaseAmount;
            }
            else
            {
                report.InputTax += row.SignedTax;
                report.PurchaseBase += row.IsReturn ? -row.BaseAmount : row.BaseAmount;
            }
        }

        report.OutputTax = Math.Round(report.OutputTax, 2);
        report.InputTax = Math.Round(report.InputTax, 2);
        report.SalesBase = Math.Round(report.SalesBase, 2);
        report.PurchaseBase = Math.Round(report.PurchaseBase, 2);
        return report;
    }

    public async Task<AgingReport> GetAgingReportAsync(DateTime asOfDate)
    {
        var report = new AgingReport { AsOfDate = asOfDate };
        var receivable = new Dictionary<int, (string Name, decimal[] Buckets)>();
        var payable = new Dictionary<int, (string Name, decimal[] Buckets)>();

        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.party_id, p.name AS party_name, i.invoice_type, i.total, i.paid_amount, i.due_date
            FROM invoices i
            JOIN parties p ON p.id = i.party_id
            WHERE i.status = 1 AND (i.total - i.paid_amount) > 0
            ORDER BY i.due_date, i.id;
            """;

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
            var partyId = SqliteRead.Int(r, "party_id");
            var name = SqliteRead.Str(r, "party_name", "");
            var remaining = SqliteRead.Money(r, "total") - SqliteRead.Money(r, "paid_amount");
            if (remaining <= 0.009m) continue;

            var sign = type is InvoiceType.Sale or InvoiceType.Purchase ? 1m : -1m;
            var isReceivable = type is InvoiceType.Sale or InvoiceType.SaleReturn;
            var target = isReceivable ? receivable : payable;

            var due = SqliteRead.DateNull(r, "due_date") ?? asOfDate;
            var daysLate = (asOfDate.Date - due.Date).Days;
            var bucket = daysLate <= 0 ? 0 : daysLate <= 30 ? 1 : daysLate <= 60 ? 2 : daysLate <= 90 ? 3 : 4;

            if (!target.TryGetValue(partyId, out var entry))
            {
                entry = (name, new decimal[5]);
                target[partyId] = entry;
            }
            entry.Buckets[bucket] += sign * remaining;
        }

        report.Receivables.AddRange(BuildAgingRows(receivable));
        report.Payables.AddRange(BuildAgingRows(payable));
        return report;
    }

    private static List<AgingRow> BuildAgingRows(Dictionary<int, (string Name, decimal[] Buckets)> source) =>
        source
            .Where(x => x.Value.Buckets.Any(v => Math.Abs(v) > 0.009m))
            .Select(x => new AgingRow
            {
                PartyId = x.Key,
                PartyName = x.Value.Name,
                Current = Math.Round(x.Value.Buckets[0], 2),
                Days1To30 = Math.Round(x.Value.Buckets[1], 2),
                Days31To60 = Math.Round(x.Value.Buckets[2], 2),
                Days61To90 = Math.Round(x.Value.Buckets[3], 2),
                Over90 = Math.Round(x.Value.Buckets[4], 2)
            })
            .OrderByDescending(x => x.Total)
            .ThenBy(x => x.PartyName)
            .ToList();

    public async Task<SalesReport> GetSalesReportAsync(DateTime fromDate, DateTime toDate)
    {
        var report = new SalesReport { FromDate = fromDate, ToDate = toDate };
        var rows = new List<(int InvoiceId, InvoiceType Type, int PartyId, string PartyName, decimal Subtotal,
            decimal Discount, decimal Tax, decimal Total, int? ProductId, string ProductName, decimal Quantity,
            decimal Net, decimal TaxAmount)>();
        var invoices = new Dictionary<int, (InvoiceType Type, decimal Tax, decimal Total)>();

        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.id AS invoice_id, i.invoice_type, i.party_id, i.subtotal, i.discount_total,
                   i.tax_amount, i.total, p.name AS party_name,
                   l.product_id, COALESCE(pr.name, l.description) AS product_name,
                   l.quantity, l.unit_price, l.discount, l.tax_rate
            FROM invoices i
            JOIN invoice_lines l ON l.invoice_id = i.id
            LEFT JOIN parties p ON p.id = i.party_id
            LEFT JOIN products pr ON pr.id = l.product_id
            WHERE i.status = 1 AND i.invoice_type IN (1,3)
              AND date(i.invoice_date) BETWEEN date($from) AND date($to)
            ORDER BY i.id, l.id;
            """;
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var invoiceId = SqliteRead.Int(r, "invoice_id");
            var type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
            var net = Math.Round(SqliteRead.Dec(r, "quantity") * SqliteRead.Money(r, "unit_price")
                                 - SqliteRead.Money(r, "discount"), 2);
            var tax = Math.Round(net * SqliteRead.Dec(r, "tax_rate") / 100m, 2);

            rows.Add((invoiceId, type, SqliteRead.Int(r, "party_id"), SqliteRead.Str(r, "party_name", ""),
                SqliteRead.Money(r, "subtotal"), SqliteRead.Money(r, "discount_total"),
                SqliteRead.Money(r, "tax_amount"), SqliteRead.Money(r, "total"),
                SqliteRead.IntNull(r, "product_id"), SqliteRead.Str(r, "product_name", ""),
                SqliteRead.Dec(r, "quantity"), net, tax));

            invoices[invoiceId] = (type, SqliteRead.Money(r, "tax_amount"), SqliteRead.Money(r, "total"));
        }

        foreach (var (type, tax, total) in invoices.Values)
        {
            if (type == InvoiceType.Sale)
            {
                report.TotalSales += total;
                report.TotalTax += tax;
            }
            else
            {
                report.TotalReturns += total;
                report.TotalTax -= tax;
            }
        }
        report.InvoiceCount = invoices.Count;
        report.TotalSales = Math.Round(report.TotalSales, 2);
        report.TotalReturns = Math.Round(report.TotalReturns, 2);
        report.TotalTax = Math.Round(report.TotalTax, 2);

        var products = new Dictionary<string, SalesReportRow>();
        var customers = new Dictionary<int, SalesReportRow>();
        foreach (var group in rows.GroupBy(x => x.InvoiceId))
        {
            var first = group.First();
            var factor = first.Subtotal > 0 ? (first.Subtotal - first.Discount) / first.Subtotal : 1m;
            var sign = first.Type == InvoiceType.Sale ? 1m : -1m;

            foreach (var row in group)
            {
                var key = row.ProductId is int pid ? $"p:{pid}" : $"d:{row.ProductName}";
                if (!products.TryGetValue(key, out var product))
                {
                    product = new SalesReportRow { Id = row.ProductId ?? 0, Name = row.ProductName };
                    products[key] = product;
                }
                product.Quantity += sign * row.Quantity;
                product.NetAmount += sign * Math.Round(row.Net * factor, 2);
                product.Tax += sign * row.TaxAmount;

                if (!customers.TryGetValue(row.PartyId, out var customer))
                {
                    customer = new SalesReportRow { Id = row.PartyId, Name = row.PartyName };
                    customers[row.PartyId] = customer;
                }
                customer.Quantity += sign * row.Quantity;
                customer.NetAmount += sign * Math.Round(row.Net * factor, 2);
                customer.Tax += sign * row.TaxAmount;
            }
        }

        report.ByProduct = FinalizeSalesRows(products.Values);
        report.ByCustomer = FinalizeSalesRows(customers.Values);
        return report;
    }

    private static List<SalesReportRow> FinalizeSalesRows(IEnumerable<SalesReportRow> rows) =>
        rows.Where(x => Math.Abs(x.NetAmount) > 0.009m || Math.Abs(x.Tax) > 0.009m)
            .Select(x =>
            {
                x.NetAmount = Math.Round(x.NetAmount, 2);
                x.Tax = Math.Round(x.Tax, 2);
                return x;
            })
            .OrderByDescending(x => x.NetAmount)
            .ThenBy(x => x.Name)
            .ToList();

    public async Task<GrossProfitReport> GetGrossProfitReportAsync(DateTime fromDate, DateTime toDate)
    {
        var report = new GrossProfitReport { FromDate = fromDate, ToDate = toDate };
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT p.id AS product_id, p.name AS product_name,
                   SUM(CASE WHEN i.invoice_type=1 THEN il.quantity ELSE -il.quantity END) AS qty,
                   SUM(CASE WHEN i.invoice_type=1 THEN (il.quantity * il.unit_price - il.discount)
                            ELSE - (il.quantity * il.unit_price - il.discount) END) AS revenue
            FROM invoice_lines il
            JOIN invoices i ON i.id = il.invoice_id
            JOIN products p ON p.id = il.product_id
            WHERE i.status = 1
              AND i.invoice_type IN (1, 3)
              AND date(i.invoice_date) BETWEEN date($from) AND date($to)
            GROUP BY p.id, p.name
            HAVING ABS(SUM(CASE WHEN i.invoice_type=1 THEN il.quantity ELSE -il.quantity END)) > 0.0001
                OR ABS(SUM(CASE WHEN i.invoice_type=1 THEN (il.quantity * il.unit_price - il.discount) ELSE -(il.quantity * il.unit_price - il.discount) END)) > 0.009;
            """;
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));

        var rows = new Dictionary<int, GrossProfitRow>();
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var id = SqliteRead.Int(r, "product_id");
                rows[id] = new GrossProfitRow
                {
                    ProductId = id,
                    ProductName = SqliteRead.Str(r, "product_name", ""),
                    Quantity = SqliteRead.Dec(r, "qty"),
                    Revenue = Math.Round(SqliteRead.Money(r, "revenue"), 2)
                };
            }
        }

        var cogs = c.CreateCommand();
        cogs.CommandText = """
            SELECT m.product_id,
                   SUM(CASE WHEN m.type = 2 THEN m.total_cost ELSE -m.total_cost END) AS cogs
            FROM inventory_movements m
            JOIN invoices i ON i.id = m.source_id AND m.source_type = 2
            WHERE i.status = 1
              AND i.invoice_type IN (1, 3)
              AND date(m.movement_date) BETWEEN date($from) AND date($to)
            GROUP BY m.product_id;
            """;
        cogs.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cogs.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));
        await using (var r = await cogs.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var id = SqliteRead.Int(r, "product_id");
                var cost = Math.Round(SqliteRead.Money(r, "cogs"), 2);
                if (rows.TryGetValue(id, out var row)) row.Cogs = cost;
                else rows[id] = new GrossProfitRow { ProductId = id, ProductName = $"کالا #{id}", Cogs = cost };
            }
        }

        report.Rows = rows.Values.OrderByDescending(x => x.GrossProfit).ThenBy(x => x.ProductName, StringComparer.CurrentCulture).ToList();
        return report;
    }

    public async Task<InvoiceProfitReport> GetInvoiceProfitReportAsync(DateTime fromDate, DateTime toDate)
    {
        var report = new InvoiceProfitReport { FromDate = fromDate, ToDate = toDate };
        await using var c = await _database.OpenAsync();

        var cogsByInvoice = new Dictionary<int, decimal>();
        var cogsCmd = c.CreateCommand();
        cogsCmd.CommandText = """
            SELECT m.source_id AS invoice_id,
                   SUM(CASE WHEN m.type = 2 THEN m.total_cost ELSE -m.total_cost END) AS cogs
            FROM inventory_movements m
            JOIN invoices i ON i.id = m.source_id AND m.source_type IN ('sale', 'sale_return')
            WHERE i.status = 1
              AND i.invoice_type IN (1, 3)
              AND date(i.invoice_date) BETWEEN date($from) AND date($to)
            GROUP BY m.source_id;
            """;
        cogsCmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cogsCmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));
        await using (var r = await cogsCmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
                cogsByInvoice[SqliteRead.Int(r, "invoice_id")] = Math.Round(SqliteRead.Money(r, "cogs"), 2);
        }

        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.id, i.number, i.invoice_date, i.invoice_type, p.name AS party_name,
                   i.subtotal, i.discount_total, i.tax_amount
            FROM invoices i
            JOIN parties p ON p.id = i.party_id
            WHERE i.status = 1
              AND i.invoice_type IN (1, 3)
              AND date(i.invoice_date) BETWEEN date($from) AND date($to)
            ORDER BY i.invoice_date DESC, i.id DESC;
            """;
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var id = SqliteRead.Int(r, "id");
                var type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
                var sign = type == InvoiceType.SaleReturn ? -1m : 1m;
                var netRevenue = Math.Round(SqliteRead.Money(r, "subtotal") - SqliteRead.Money(r, "discount_total"), 2);
                var cogs = cogsByInvoice.TryGetValue(id, out var value) ? value : 0m;
                report.Rows.Add(new InvoiceProfitRow
                {
                    InvoiceId = id,
                    Number = SqliteRead.Str(r, "number", ""),
                    InvoiceDate = SqliteRead.Date(r, "invoice_date"),
                    PartyName = SqliteRead.Str(r, "party_name", ""),
                    Type = type,
                    Revenue = Math.Round(sign * netRevenue, 2),
                    Cogs = Math.Round(cogs, 2)
                });
            }
        }
        return report;
    }
    public async Task<CashFlowReport> GetCashFlowReportAsync(DateTime fromDate, DateTime toDate)
    {
        var report = new CashFlowReport { FromDate = fromDate, ToDate = toDate };
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT t.tx_date, t.number, t.type, t.amount, t.description,
                   p.name AS party_name,
                   COALESCE(cb.name, b.bank_name || ' — ' || b.name, '') AS account_name
            FROM cash_transactions t
            LEFT JOIN parties p ON p.id = t.party_id
            LEFT JOIN cashboxes cb ON cb.id = t.cashbox_id
            LEFT JOIN banks b ON b.id = t.bank_id
            WHERE date(t.tx_date) BETWEEN date($from) AND date($to) AND t.type IN (1,2)
            ORDER BY t.tx_date, t.id;
            """;
        cmd.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(toDate));

        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync())
        {
            var inflow = SqliteRead.Int(r, "type") == 1;
            var amount = SqliteRead.Money(r, "amount");
            report.Rows.Add(new CashFlowRow
            {
                Date = SqliteRead.Date(r, "tx_date"),
                Number = SqliteRead.Str(r, "number", ""),
                IsInflow = inflow,
                PartyName = SqliteRead.Str(r, "party_name") ?? "",
                AccountName = SqliteRead.Str(r, "account_name", ""),
                Description = SqliteRead.Str(r, "description") ?? "",
                Inflow = inflow ? amount : 0m,
                Outflow = inflow ? 0m : amount
            });
            if (inflow) report.Inflow += amount;
            else report.Outflow += amount;
        }

        report.Inflow = Math.Round(report.Inflow, 2);
        report.Outflow = Math.Round(report.Outflow, 2);
        return report;
    }

    /// <summary>
    /// Closes every revenue and expense account up to <paramref name="asOfDate"/>
    /// by posting a single closing entry to retained earnings (account 3102).
    /// The entry is tagged with <see cref="JournalSource.Closing"/> so that
    /// profit-and-loss reports keep showing the original period figures.
    /// </summary>
    public async Task<ServiceResult<int>> CloseYearAsync(DateTime asOfDate)
    {
        if (!AccessSession.Can(Permission.ManageAccounting)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        var yearStart = PersianDateUtil.StartOfYear(asOfDate);
        var yearEnd = PersianDateUtil.EndOfYear(asOfDate);
        var effectiveDate = asOfDate.Date > yearEnd ? yearEnd : asOfDate.Date;
        var yearLabel = FaText.Number(PersianDateUtil.Year(asOfDate));

        await using var c = await _database.OpenAsync();

        var alreadyClosed = c.CreateCommand();
        alreadyClosed.CommandText = """
            SELECT COUNT(*) FROM journal_entries
            WHERE source_type=$source AND date(entry_date) BETWEEN date($from) AND date($to);
            """;
        alreadyClosed.Parameters.AddWithValue("$source", (int)JournalSource.Closing);
        alreadyClosed.Parameters.AddWithValue("$from", SqliteRead.IsoDate(yearStart));
        alreadyClosed.Parameters.AddWithValue("$to", SqliteRead.IsoDate(yearEnd));
        if (Convert.ToInt32(await alreadyClosed.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail($"سال مالی {yearLabel} قبلاً بسته شده است.");

        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT a.id, a.code, a.name, COALESCE(SUM(l.debit - l.credit), 0) AS net
            FROM accounts a
            JOIN journal_lines l ON l.account_id = a.id
            JOIN journal_entries e ON e.id = l.entry_id
            WHERE a.is_postable = 1 AND a.type IN (4, 5) AND e.status IN (1, 2)
              AND date(e.entry_date) <= date($to)
            GROUP BY a.id, a.code, a.name
            HAVING COALESCE(SUM(l.debit - l.credit), 0) <> 0
            ORDER BY a.code;
            """;
        cmd.Parameters.AddWithValue("$to", SqliteRead.IsoDate(effectiveDate));

        var lines = new List<LedgerLineData>();
        var debits = 0m;
        var credits = 0m;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var accountId = SqliteRead.Int(r, "id");
                var name = SqliteRead.Str(r, "name", "");
                var net = Math.Round(SqliteRead.Money(r, "net"), 2);
                if (net == 0) continue;

                if (net < 0)
                {
                    var amount = -net;
                    lines.Add(new LedgerLineData(accountId, amount, 0m, Description: "بستن حساب " + name));
                    debits += amount;
                }
                else
                {
                    lines.Add(new LedgerLineData(accountId, 0m, net, Description: "بستن حساب " + name));
                    credits += net;
                }
            }
        }

        if (lines.Count == 0)
            return ServiceResult<int>.Fail("حساب‌های درآمد و هزینه برای بستن سال مالی مانده‌ای ندارند.");

        int retainedId;
        var retained = c.CreateCommand();
        retained.CommandText = "SELECT id, is_postable, is_active FROM accounts WHERE code='3102';";
        await using (var rr = await retained.ExecuteReaderAsync())
        {
            if (!await rr.ReadAsync())
                return ServiceResult<int>.Fail("حساب «سود و زیان انباشته» (کد ۳۱۰۲) یافت نشد.");
            if (SqliteRead.Int(rr, "is_postable") == 0 || SqliteRead.Int(rr, "is_active") == 0)
                return ServiceResult<int>.Fail("حساب «سود و زیان انباشته» قابل استفاده در سند نیست.");
            retainedId = SqliteRead.Int(rr, "id");
        }

        var difference = Math.Round(debits - credits, 2);
        if (difference > 0.009m)
            lines.Add(new LedgerLineData(retainedId, 0m, difference,
                Description: $"سود سال مالی {yearLabel}"));
        else if (difference < -0.009m)
            lines.Add(new LedgerLineData(retainedId, -difference, 0m,
                Description: $"زیان سال مالی {yearLabel}"));

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", effectiveDate), 5);
        var entryId = await LedgerWriter.PostAsync(c, tx, effectiveDate,
            $"بستن سال مالی {yearLabel}", JournalSource.Closing, null, lines, number);
        await tx.CommitAsync();
        return ServiceResult<int>.Ok(entryId);
    }
}
