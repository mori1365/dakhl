using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class PayrollService : IPayrollService
{
    private readonly SqliteDatabase _database;

    public PayrollService(SqliteDatabase database) => _database = database;

    public async Task<List<PayrollEntry>> GetAllAsync(DateTime? fromDate = null, DateTime? toDate = null,
        string? search = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT w.*, p.name AS party_name
            FROM payroll_entries w
            JOIN parties p ON p.id = w.party_id
            WHERE ($from IS NULL OR date(w.pay_date) >= date($from))
              AND ($to IS NULL OR date(w.pay_date) <= date($to))
              AND ($search = '' OR p.name LIKE '%' || $search || '%'
                   OR IFNULL(w.description, '') LIKE '%' || $search || '%')
            ORDER BY w.pay_date DESC, w.id DESC;
            """;
        cmd.Parameters.AddWithValue("$from", fromDate is null ? DBNull.Value : SqliteRead.IsoDate(fromDate.Value));
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<PayrollEntry>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Map(r));
        return list;
    }

    public async Task<ServiceResult<int>> SaveAsync(PayrollEntry entry)
    {
        if (!AccessSession.Can(Permission.ManagePayroll)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (entry.Id != 0)
            return ServiceResult<int>.Fail("برای اصلاح حقوق، رکورد قبلی را حذف و رکورد جدید ثبت کنید.");
        if (entry.PartyId <= 0) return ServiceResult<int>.Fail("کارمند را انتخاب کنید.");
        if (entry.BaseSalary < 0 || entry.Allowances < 0 || entry.Overtime < 0 || entry.Insurance < 0 ||
            entry.Tax < 0 || entry.Deductions < 0 || entry.LeaveDays < 0)
            return ServiceResult<int>.Fail("مبالغ حقوق و مرخصی نمی‌توانند منفی باشند.");
        if (entry.Gross <= 0) return ServiceResult<int>.Fail("جمع حقوق باید بیشتر از صفر باشد.");
        if (entry.TotalDeductions > entry.Gross)
            return ServiceResult<int>.Fail("جمع کسورات (کسورات، بیمه و مالیات) نمی‌تواند بیشتر از جمع حقوق باشد.");
        entry.Description = string.IsNullOrWhiteSpace(entry.Description) ? null : entry.Description.Trim();

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var party = c.CreateCommand();
        party.Transaction = tx;
        party.CommandText = "SELECT name FROM parties WHERE id=$id";
        party.Parameters.AddWithValue("$id", entry.PartyId);
        var partyName = Convert.ToString(await party.ExecuteScalarAsync());
        if (string.IsNullOrWhiteSpace(partyName))
            return ServiceResult<int>.Fail("کارمند انتخاب‌شده یافت نشد.");
        entry.PartyName = partyName;

        var salaryId = await AccountIdAsync(c, tx, "5104");
        var payableId = await AccountIdAsync(c, tx, "2103");
        if (salaryId is null || payableId is null)
            return ServiceResult<int>.Fail("حساب‌های حقوق و دستمزد در کدینگ یافت نشدند.");

        var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO payroll_entries(pay_date, party_id, base_salary, allowances, overtime, insurance,
                tax, deductions, leave_days, description, journal_entry_id, created_at)
            VALUES($date, $party, $base, $allow, $overtime, $insurance, $tax, $deduct, $leave, $desc, NULL, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$date", SqliteRead.IsoDate(entry.PayDate));
        insert.Parameters.AddWithValue("$party", entry.PartyId);
        insert.Parameters.AddWithValue("$base", Money.Param(entry.BaseSalary));
        insert.Parameters.AddWithValue("$allow", Money.Param(entry.Allowances));
        insert.Parameters.AddWithValue("$overtime", Money.Param(entry.Overtime));
        insert.Parameters.AddWithValue("$insurance", Money.Param(entry.Insurance));
        insert.Parameters.AddWithValue("$tax", Money.Param(entry.Tax));
        insert.Parameters.AddWithValue("$deduct", Money.Param(entry.Deductions));
        insert.Parameters.AddWithValue("$leave", (double)entry.LeaveDays);
        insert.Parameters.AddWithValue("$desc", (object?)entry.Description ?? DBNull.Value);
        insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        var id = Convert.ToInt32(await insert.ExecuteScalarAsync());

        var lines = new List<LedgerLineData>
        {
            new(salaryId.Value, entry.Gross, 0m, Description: $"حقوق و مزایای {partyName}"),
            new(payableId.Value, 0m, entry.Net, Description: $"حقوق قابل پرداخت {partyName}")
        };
        if (entry.TotalDeductions > 0.009m)
        {
            var deductionId = await AccountIdAsync(c, tx, "2105");
            if (deductionId is null)
                return ServiceResult<int>.Fail("حساب کسورات حقوق در کدینگ یافت نشد.");
            lines.Add(new LedgerLineData(deductionId.Value, 0m, entry.TotalDeductions,
                Description: $"کسورات، بیمه و مالیات حقوق {partyName}"));
        }

        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", entry.PayDate), 5);
        var journalId = await LedgerWriter.PostAsync(c, tx, entry.PayDate,
            $"حقوق و دستمزد {partyName}", JournalSource.Payroll, null, lines, number);

        var link = c.CreateCommand();
        link.Transaction = tx;
        link.CommandText = "UPDATE payroll_entries SET journal_entry_id=$journal WHERE id=$id";
        link.Parameters.AddWithValue("$journal", journalId);
        link.Parameters.AddWithValue("$id", id);
        await link.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(id);
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManagePayroll)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var find = c.CreateCommand();
        find.CommandText = "SELECT journal_entry_id FROM payroll_entries WHERE id=$id";
        find.Parameters.AddWithValue("$id", id);
        var journalValue = await find.ExecuteScalarAsync();
        if (journalValue is null && Convert.ToInt32(await ScalarAsync(c,
                "SELECT COUNT(*) FROM payroll_entries WHERE id=$id", ("$id", id))) == 0)
            return ServiceResult.Fail("رکورد حقوق یافت نشد.");

        int? journalId = journalValue is null or DBNull ? null : Convert.ToInt32(journalValue);

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        if (journalId is int entryId)
        {
            var linesCmd = c.CreateCommand();
            linesCmd.Transaction = tx;
            linesCmd.CommandText = """
                SELECT account_id, party_id, debit, credit, description
                FROM journal_lines WHERE entry_id=$entry;
                """;
            linesCmd.Parameters.AddWithValue("$entry", entryId);
            var reversed = new List<LedgerLineData>();
            await using (var r = await linesCmd.ExecuteReaderAsync())
            {
                while (await r.ReadAsync())
                {
                    reversed.Add(new LedgerLineData(
                        SqliteRead.Int(r, "account_id"),
                        SqliteRead.Money(r, "credit"),
                        SqliteRead.Money(r, "debit"),
                        SqliteRead.IntNull(r, "party_id"),
                        "برگشت حقوق — " + SqliteRead.Str(r, "description", "")));
                }
            }

            if (reversed.Count > 0)
            {
                var number = await NumberSequence.NextAsync(c, tx,
                    NumberSequence.YearPrefix("JV", DateTime.Today), 5);
                await LedgerWriter.PostAsync(c, tx, DateTime.Today,
                    "برگشت سند حقوق و دستمزد", JournalSource.Payroll, entryId, reversed, number);

                var mark = c.CreateCommand();
                mark.Transaction = tx;
                mark.CommandText = "UPDATE journal_entries SET status=2 WHERE id=$id";
                mark.Parameters.AddWithValue("$id", entryId);
                await mark.ExecuteNonQueryAsync();
            }
        }

        var del = c.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM payroll_entries WHERE id=$id";
        del.Parameters.AddWithValue("$id", id);
        await del.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    private static PayrollEntry Map(SqliteDataReader r) => new()
    {
        Id = SqliteRead.Int(r, "id"),
        PayDate = SqliteRead.Date(r, "pay_date"),
        PartyId = SqliteRead.Int(r, "party_id"),
        PartyName = SqliteRead.Str(r, "party_name", ""),
        BaseSalary = SqliteRead.Money(r, "base_salary"),
        Allowances = SqliteRead.Money(r, "allowances"),
        Overtime = SqliteRead.Money(r, "overtime"),
        Insurance = SqliteRead.Money(r, "insurance"),
        Tax = SqliteRead.Money(r, "tax"),
        Deductions = SqliteRead.Money(r, "deductions"),
        LeaveDays = SqliteRead.Dec(r, "leave_days"),
        Description = SqliteRead.Str(r, "description"),
        JournalEntryId = SqliteRead.IntNull(r, "journal_entry_id")
    };

    private static async Task<long> ScalarAsync(SqliteConnection c, string sql,
        params (string Name, object Value)[] parameters)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var parameter in parameters)
            cmd.Parameters.AddWithValue(parameter.Name, parameter.Value);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 0L);
    }

    private static async Task<int?> AccountIdAsync(SqliteConnection c, SqliteTransaction tx, string code)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM accounts WHERE code=$c AND is_active=1 AND is_postable=1";
        cmd.Parameters.AddWithValue("$c", code);
        var value = await cmd.ExecuteScalarAsync();
        return value is null or DBNull ? null : Convert.ToInt32(value);
    }
}
