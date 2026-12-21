using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class JournalService : IJournalService
{
    private readonly SqliteDatabase _database;

    public JournalService(SqliteDatabase database) => _database = database;

    public async Task<List<JournalEntry>> GetAllAsync(DateTime? fromDate = null, DateTime? toDate = null, string? search = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM journal_entries
            WHERE ($from IS NULL OR date(entry_date) >= date($from))
              AND ($to IS NULL OR date(entry_date) <= date($to))
              AND ($search = '' OR number LIKE '%' || $search || '%' OR description LIKE '%' || $search || '%')
            ORDER BY entry_date DESC, id DESC;
            """;
        cmd.Parameters.AddWithValue("$from", fromDate is null ? DBNull.Value : SqliteRead.IsoDate(fromDate.Value));
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var entries = new List<JournalEntry>();
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync()) entries.Add(Mappers.Journal(r));
        }

        if (entries.Count == 0) return entries;
        var ids = string.Join(",", entries.Select(x => x.Id));
        var lineCmd = c.CreateCommand();
        lineCmd.CommandText = $"""
            SELECT l.*, a.code AS account_code, a.name AS account_name, p.name AS party_name,
                   l.description AS line_description
            FROM journal_lines l
            JOIN accounts a ON a.id = l.account_id
            LEFT JOIN parties p ON p.id = l.party_id
            WHERE l.entry_id IN ({ids})
            ORDER BY l.entry_id, l.id;
            """;
        var map = entries.ToDictionary(x => x.Id);
        await using var lr = await lineCmd.ExecuteReaderAsync();
        while (await lr.ReadAsync())
        {
            var entryId = SqliteRead.Int(lr, "entry_id");
            if (map.TryGetValue(entryId, out var entry))
                entry.Lines.Add(Mappers.JournalLine(lr));
        }
        return entries;
    }

    public async Task<JournalEntry?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM journal_entries WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        JournalEntry? entry = null;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (await r.ReadAsync()) entry = Mappers.Journal(r);
        }
        if (entry is null) return null;

        var lineCmd = c.CreateCommand();
        lineCmd.CommandText = """
            SELECT l.*, a.code AS account_code, a.name AS account_name, p.name AS party_name,
                   l.description AS line_description
            FROM journal_lines l JOIN accounts a ON a.id = l.account_id
            LEFT JOIN parties p ON p.id = l.party_id
            WHERE l.entry_id = $id ORDER BY l.id;
            """;
        lineCmd.Parameters.AddWithValue("$id", id);
        await using var lr = await lineCmd.ExecuteReaderAsync();
        while (await lr.ReadAsync()) entry.Lines.Add(Mappers.JournalLine(lr));
        return entry;
    }

    public async Task<ServiceResult<int>> CreateAsync(JournalEntry entry)
    {
        if (!AccessSession.Can(Permission.ManageAccounting)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(entry.Description))
            return ServiceResult<int>.Fail("شرح سند الزامی است.");
        var lines = entry.Lines.Where(x => x.AccountId > 0 && (x.Debit != 0 || x.Credit != 0)).ToList();
        if (lines.Count < 2)
            return ServiceResult<int>.Fail("سند باید حداقل دو ردیف حساب داشته باشد.");
        if (lines.Any(x => x.Debit < 0 || x.Credit < 0))
            return ServiceResult<int>.Fail("مبلغ بدهکار یا بستانکار نمی‌تواند منفی باشد.");
        if (lines.Any(x => x.Debit > 0 && x.Credit > 0))
            return ServiceResult<int>.Fail("در هر ردیف فقط یکی از مبالغ بدهکار یا بستانکار را وارد کنید.");

        var debit = Math.Round(lines.Sum(x => x.Debit), 2);
        var credit = Math.Round(lines.Sum(x => x.Credit), 2);
        if (Math.Abs(debit - credit) > 0.009m)
            return ServiceResult<int>.Fail($"سند متعادل نیست. بدهکار {debit:N0} و بستانکار {credit:N0} است.");

        await using var c = await _database.OpenAsync();
        foreach (var line in lines)
        {
            var check = c.CreateCommand();
            check.CommandText = "SELECT is_postable, is_active FROM accounts WHERE id=$id";
            check.Parameters.AddWithValue("$id", line.AccountId);
            await using var r = await check.ExecuteReaderAsync();
            if (!await r.ReadAsync()) return ServiceResult<int>.Fail("یکی از حساب‌های سند یافت نشد.");
            if (SqliteRead.Int(r, "is_postable") == 0)
                return ServiceResult<int>.Fail("حساب‌های کل و گروهی قابل استفاده در سند نیستند.");
            if (SqliteRead.Int(r, "is_active") == 0)
                return ServiceResult<int>.Fail("استفاده از حساب غیرفعال مجاز نیست.");
        }

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        try
        {
            await FiscalLock.EnsureOpenAsync(c, entry.EntryDate, "ثبت سند");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<int>.Fail(ex.Message);
        }
        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", entry.EntryDate), 5);
        var id = await LedgerWriter.PostAsync(c, tx, entry.EntryDate, entry.Description,
            JournalSource.Manual, null,
            lines.Select(x => new LedgerLineData(x.AccountId, x.Debit, x.Credit, x.PartyId, x.Description)),
            number);
        await tx.CommitAsync();
        return ServiceResult<int>.Ok(id);
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageAccounting)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        var entry = await GetByIdAsync(id);
        if (entry is null) return ServiceResult.Fail("سند یافت نشد.");
        if (entry.Status != JournalStatus.Draft)
            return ServiceResult.Fail("فقط سند پیش‌نویس قابل حذف است؛ برای سند ثبت‌شده از برگشت استفاده کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        try
        {
            await FiscalLock.EnsureOpenAsync(c, entry.EntryDate, "حذف سند");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
        var delLines = c.CreateCommand();
        delLines.Transaction = tx;
        delLines.CommandText = "DELETE FROM journal_lines WHERE entry_id=$id";
        delLines.Parameters.AddWithValue("$id", id);
        await delLines.ExecuteNonQueryAsync();
        var del = c.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM journal_entries WHERE id=$id";
        del.Parameters.AddWithValue("$id", id);
        await del.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ReverseAsync(int id, DateTime date)
    {
        if (!AccessSession.Can(Permission.ManageAccounting)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        var entry = await GetByIdAsync(id);
        if (entry is null) return ServiceResult.Fail("سند یافت نشد.");
        if (entry.Status != JournalStatus.Posted) return ServiceResult.Fail("تنها سند ثبت‌شده قابل برگشت است.");
        if (entry.Lines.Count == 0) return ServiceResult.Fail("سند فاقد ردیف است.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        try
        {
            await FiscalLock.EnsureOpenAsync(c, date, "برگشت سند");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", date), 5);
        await LedgerWriter.PostAsync(c, tx, date, $"برگشت سند {entry.Number} — {entry.Description}",
            JournalSource.Manual, id,
            entry.Lines.Select(x => new LedgerLineData(x.AccountId, x.Credit, x.Debit, x.PartyId,
                $"برگشت: {x.Description ?? entry.Description}")), number);

        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = "UPDATE journal_entries SET status=2 WHERE id=$id";
        update.Parameters.AddWithValue("$id", id);
        await update.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }
}
