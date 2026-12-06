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
        return Convert.ToDecimal(await cmd.ExecuteScalarAsync() ?? 0d);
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
        var running = Convert.ToDecimal(await openingCmd.ExecuteScalarAsync() ?? 0d);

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
            var debit = SqliteRead.Dec(r, "debit");
            var credit = SqliteRead.Dec(r, "credit");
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
                Debit = SqliteRead.Dec(r, "debit"),
                Credit = SqliteRead.Dec(r, "credit")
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
                Debit = SqliteRead.Dec(r, "debit"),
                Credit = SqliteRead.Dec(r, "credit")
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
}
