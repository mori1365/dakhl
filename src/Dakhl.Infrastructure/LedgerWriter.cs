namespace Dakhl.Infrastructure;

internal sealed record LedgerLineData(
    int AccountId,
    decimal Debit,
    decimal Credit,
    int? PartyId = null,
    string? Description = null,
    int? ChequeId = null,
    int? InstallmentId = null,
    int? InvoiceId = null);

internal static class LedgerWriter
{
    public static async Task<int> PostAsync(
        SqliteConnection connection,
        SqliteTransaction tx,
        DateTime date,
        string description,
        JournalSource source,
        int? sourceId,
        IEnumerable<LedgerLineData> lines,
        string? number = null,
        CancellationToken ct = default)
    {
        await FiscalLock.EnsureOpenAsync(connection, date, "ثبت سند", ct);

        var rows = lines
            .Select(x => x with { Debit = Money.Round(x.Debit), Credit = Money.Round(x.Credit) })
            .ToList();
        var debit = Math.Round(rows.Sum(x => x.Debit), 2);
        var credit = Math.Round(rows.Sum(x => x.Credit), 2);
        if (Math.Abs(debit - credit) > 0.009m)
            throw new InvalidOperationException($"سند حسابداری متعادل نیست. بدهکار: {debit:N0} / بستانکار: {credit:N0}");
        if (rows.Count < 2)
            throw new InvalidOperationException("سند حسابداری باید حداقل دو ردیف داشته باشد.");

        number ??= await NumberSequence.NextAsync(connection, tx,
            NumberSequence.YearPrefix("JV", date), 5);

        var insert = connection.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO journal_entries(number, entry_date, description, source_type, source_id, status, created_at, posted_at)
            VALUES($number, $date, $description, $source, $sourceId, 1, $created, $posted);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$number", number);
        insert.Parameters.AddWithValue("$date", SqliteRead.Iso(date));
        insert.Parameters.AddWithValue("$description", description);
        insert.Parameters.AddWithValue("$source", (int)source);
        insert.Parameters.AddWithValue("$sourceId", (object?)sourceId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        insert.Parameters.AddWithValue("$posted", SqliteRead.Iso(DateTime.Now));
        var entryId = Convert.ToInt32(await insert.ExecuteScalarAsync(ct));

        foreach (var row in rows)
        {
            var line = connection.CreateCommand();
            line.Transaction = tx;
            line.CommandText = """
                INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit, description, cheque_id, installment_id, invoice_id)
                VALUES($entry, $account, $party, $debit, $credit, $desc, $cheque, $installment, $invoice);
                """;
            line.Parameters.AddWithValue("$entry", entryId);
            line.Parameters.AddWithValue("$account", row.AccountId);
            line.Parameters.AddWithValue("$party", (object?)row.PartyId ?? DBNull.Value);
            line.Parameters.AddWithValue("$debit", Money.Param(row.Debit));
            line.Parameters.AddWithValue("$credit", Money.Param(row.Credit));
            line.Parameters.AddWithValue("$desc", (object?)row.Description ?? DBNull.Value);
            line.Parameters.AddWithValue("$cheque", (object?)row.ChequeId ?? DBNull.Value);
            line.Parameters.AddWithValue("$installment", (object?)row.InstallmentId ?? DBNull.Value);
            line.Parameters.AddWithValue("$invoice", (object?)row.InvoiceId ?? DBNull.Value);
            await line.ExecuteNonQueryAsync(ct);
        }

        return entryId;
    }
}
