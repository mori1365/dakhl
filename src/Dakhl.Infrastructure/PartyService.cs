using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class PartyService : IPartyService
{
    private readonly SqliteDatabase _database;

    public PartyService(SqliteDatabase database) => _database = database;

    public async Task<List<Party>> GetAllAsync(string? search = null, bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT p.*,
                COALESCE((SELECT SUM(l.debit - l.credit) FROM journal_lines l
                          JOIN journal_entries e ON e.id = l.entry_id AND e.status IN (1,2)
                          JOIN accounts a ON a.id = l.account_id
                          WHERE l.party_id = p.id AND a.type = 1), 0) AS receivable,
                COALESCE((SELECT SUM(l.credit - l.debit) FROM journal_lines l
                          JOIN journal_entries e ON e.id = l.entry_id AND e.status IN (1,2)
                          JOIN accounts a ON a.id = l.account_id
                          WHERE l.party_id = p.id AND a.type = 2), 0) AS payable
            FROM parties p
            WHERE ($search = '' OR p.name LIKE '%' || $search || '%' OR p.code LIKE '%' || $search || '%'
                   OR p.mobile LIKE '%' || $search || '%')
              AND ($includeInactive = 1 OR p.is_active = 1)
            ORDER BY p.name;
            """;
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        cmd.Parameters.AddWithValue("$includeInactive", includeInactive ? 1 : 0);
        var list = new List<Party>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Party(r));
        return list;
    }

    public async Task<Party?> GetByIdAsync(int id)
    {
        var all = await GetAllAsync(null, true);
        return all.FirstOrDefault(x => x.Id == id);
    }

    public async Task<ServiceResult<int>> SaveAsync(Party party)
    {
        if (!AccessSession.Can(Permission.ManageParties)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(party.Name)) return ServiceResult<int>.Fail("نام شخص الزامی است.");
        party.Name = party.Name.Trim();
        if (string.IsNullOrWhiteSpace(party.Code))
            party.Code = "P-" + DateTime.Now.Ticks.ToString()[^6..];

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var dup = c.CreateCommand();
        dup.Transaction = tx;
        dup.CommandText = "SELECT COUNT(*) FROM parties WHERE code=$code AND id<>$id";
        dup.Parameters.AddWithValue("$code", party.Code.Trim());
        dup.Parameters.AddWithValue("$id", party.Id);
        if (Convert.ToInt32(await dup.ExecuteScalarAsync()) > 0)
            return ServiceResult<int>.Fail("کد شخص تکراری است.");

        if (party.Id == 0)
        {
            var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO parties(code, name, type, national_id, economic_code, phone, mobile, email,
                    address, postal_code, credit_limit, opening_balance, is_active, notes, created_at)
                VALUES($code, $name, $type, $national, $economic, $phone, $mobile, $email,
                    $address, $postal, $credit, $opening, $active, $notes, $created);
                SELECT last_insert_rowid();
                """;
            AddPartyParameters(insert, party);
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            party.Id = Convert.ToInt32(await insert.ExecuteScalarAsync());
        }
        else
        {
            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = """
                UPDATE parties SET code=$code, name=$name, type=$type, national_id=$national,
                    economic_code=$economic, phone=$phone, mobile=$mobile, email=$email,
                    address=$address, postal_code=$postal, credit_limit=$credit,
                    opening_balance=$opening, is_active=$active, notes=$notes WHERE id=$id;
                """;
            AddPartyParameters(update, party);
            update.Parameters.AddWithValue("$id", party.Id);
            await update.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(party.Id);
    }

    private static void AddPartyParameters(SqliteCommand cmd, Party p)
    {
        cmd.Parameters.AddWithValue("$code", p.Code);
        cmd.Parameters.AddWithValue("$name", p.Name);
        cmd.Parameters.AddWithValue("$type", (int)p.Type);
        cmd.Parameters.AddWithValue("$national", (object?)p.NationalId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$economic", (object?)p.EconomicCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$phone", (object?)p.Phone ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$mobile", (object?)p.Mobile ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$email", (object?)p.Email ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$address", (object?)p.Address ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$postal", (object?)p.PostalCode ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$credit", Money.Param(p.CreditLimit));
        cmd.Parameters.AddWithValue("$opening", Money.Param(p.OpeningBalance));
        cmd.Parameters.AddWithValue("$active", p.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$notes", (object?)p.Notes ?? DBNull.Value);
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageParties)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var used = c.CreateCommand();
        used.CommandText = """
            SELECT (SELECT COUNT(*) FROM invoices WHERE party_id=$id)
                 + (SELECT COUNT(*) FROM cheques WHERE party_id=$id)
                 + (SELECT COUNT(*) FROM installment_plans WHERE party_id=$id)
                 + (SELECT COUNT(*) FROM cash_transactions WHERE party_id=$id)
                 + (SELECT COUNT(*) FROM journal_lines WHERE party_id=$id);
            """;
        used.Parameters.AddWithValue("$id", id);
        var count = Convert.ToInt32(await used.ExecuteScalarAsync());
        if (count > 0)
            return ServiceResult.Fail("این شخص در اسناد یا فاکتورها استفاده شده و قابل حذف نیست؛ می‌توانید آن را غیرفعال کنید.");

        var cmd = c.CreateCommand();
        cmd.CommandText = "DELETE FROM parties WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync() == 0
            ? ServiceResult.Fail("شخص مورد نظر یافت نشد.")
            : ServiceResult.Ok();
    }

    public async Task<List<LedgerRow>> GetStatementAsync(int partyId, DateTime fromDate, DateTime toDate)
    {
        await using var c = await _database.OpenAsync();
        var opening = c.CreateCommand();
        opening.CommandText = """
            SELECT COALESCE(SUM(l.debit - l.credit), 0)
            FROM journal_lines l JOIN journal_entries e ON e.id = l.entry_id
            WHERE l.party_id = $id AND e.status IN (1,2) AND date(e.entry_date) < date($from);
            """;
        opening.Parameters.AddWithValue("$id", partyId);
        opening.Parameters.AddWithValue("$from", SqliteRead.IsoDate(fromDate));
        var running = Money.FromScalar(await opening.ExecuteScalarAsync());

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
                   l.debit, l.credit
            FROM journal_lines l JOIN journal_entries e ON e.id = l.entry_id
            WHERE l.party_id = $id AND e.status IN (1,2)
              AND date(e.entry_date) BETWEEN date($from) AND date($to)
            ORDER BY e.entry_date, e.id, l.id;
            """;
        cmd.Parameters.AddWithValue("$id", partyId);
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
                Debit = debit,
                Credit = credit,
                Balance = running
            });
        }
        return rows;
    }
}
