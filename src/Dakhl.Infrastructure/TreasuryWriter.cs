namespace Dakhl.Infrastructure;

internal sealed record CashAccountRef(int? CashboxId, int? BankId, int GlAccountId, string Name, PaymentMethod Method);

internal static class TreasuryWriter
{
    public static async Task<CashAccountRef?> ResolveCashAccountAsync(
        SqliteConnection c, SqliteTransaction? tx, int? cashboxId, int? bankId)
    {
        if (cashboxId is > 0)
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, name, gl_account_id FROM cashboxes WHERE id=$id AND is_active=1";
            cmd.Parameters.AddWithValue("$id", cashboxId.Value);
            await using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync())
                return new CashAccountRef(SqliteRead.Int(r, "id"), null, SqliteRead.Int(r, "gl_account_id"),
                    SqliteRead.Str(r, "name", ""), PaymentMethod.Cash);
            return null;
        }

        if (bankId is > 0)
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT id, name, bank_name, gl_account_id FROM banks WHERE id=$id AND is_active=1";
            cmd.Parameters.AddWithValue("$id", bankId.Value);
            await using var r = await cmd.ExecuteReaderAsync();
            if (await r.ReadAsync())
                return new CashAccountRef(null, SqliteRead.Int(r, "id"), SqliteRead.Int(r, "gl_account_id"),
                    SqliteRead.Str(r, "bank_name", "") + " — " + SqliteRead.Str(r, "name", ""), PaymentMethod.Bank);
            return null;
        }
        return null;
    }

    public static async Task<int> InsertTransactionAsync(
        SqliteConnection c, SqliteTransaction tx, DateTime date, CashTransactionType type, PaymentMethod method,
        int? partyId, int? invoiceId, int? chequeId, int? installmentId,
        CashAccountRef? account, int? counterCashboxId, int? counterBankId,
        decimal amount, string? description, string? reference, int? journalId)
    {
        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("TRX", date), 4);
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cash_transactions(number, tx_date, type, method, party_id, invoice_id, cheque_id,
                installment_id, cashbox_id, bank_id, counter_cashbox_id, counter_bank_id, amount, description,
                reference, journal_entry_id, created_at)
            VALUES($number, $date, $type, $method, $party, $invoice, $cheque, $installment, $cashbox, $bank,
                $counterCashbox, $counterBank, $amount, $desc, $reference, $journal, $created);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$number", number);
        cmd.Parameters.AddWithValue("$date", SqliteRead.Iso(date));
        cmd.Parameters.AddWithValue("$type", (int)type);
        cmd.Parameters.AddWithValue("$method", (int)method);
        cmd.Parameters.AddWithValue("$party", (object?)partyId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$invoice", (object?)invoiceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cheque", (object?)chequeId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$installment", (object?)installmentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$cashbox", (object?)account?.CashboxId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bank", (object?)account?.BankId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$counterCashbox", (object?)counterCashboxId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$counterBank", (object?)counterBankId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$amount", Money.Param(amount));
        cmd.Parameters.AddWithValue("$desc", (object?)description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$reference", (object?)reference ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$journal", (object?)journalId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    public static async Task<(int TxId, int JournalId)> ReceiveAsync(
        SqliteConnection c, SqliteTransaction tx, DateTime date, int partyId, decimal amount,
        CashAccountRef account, int? invoiceId, int? chequeId, int? installmentId,
        string description, JournalSource source, int? sourceId, int? counterCashboxId = null,
        int? counterBankId = null, string counterAccountCode = "1103")
    {
        var counter = await AccountIdAsync(c, tx, counterAccountCode);
        var journalId = await LedgerWriter.PostAsync(c, tx, date, description, source, sourceId,
            new[]
            {
                new LedgerLineData(account.GlAccountId, amount, 0m, null, description),
                new LedgerLineData(counter, 0m, amount, partyId, description)
            });
        var txId = await InsertTransactionAsync(c, tx, date, CashTransactionType.Receipt, account.Method,
            partyId, invoiceId, chequeId, installmentId, account, counterCashboxId, counterBankId,
            amount, description, null, journalId);
        return (txId, journalId);
    }

    public static async Task<(int TxId, int JournalId)> PayAsync(
        SqliteConnection c, SqliteTransaction tx, DateTime date, int partyId, decimal amount,
        CashAccountRef account, int? invoiceId, int? chequeId, int? installmentId,
        string description, JournalSource source, int? sourceId, string counterAccountCode = "2101")
    {
        var counter = await AccountIdAsync(c, tx, counterAccountCode);
        var journalId = await LedgerWriter.PostAsync(c, tx, date, description, source, sourceId,
            new[]
            {
                new LedgerLineData(counter, amount, 0m, partyId, description),
                new LedgerLineData(account.GlAccountId, 0m, amount, null, description)
            });
        var txId = await InsertTransactionAsync(c, tx, date, CashTransactionType.Payment, account.Method,
            partyId, invoiceId, chequeId, installmentId, account, null, null, amount, description, null, journalId);
        return (txId, journalId);
    }

    public static async Task<int> AccountIdAsync(SqliteConnection c, SqliteTransaction? tx, string code)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT id FROM accounts WHERE code=$code";
        cmd.Parameters.AddWithValue("$code", code);
        var value = await cmd.ExecuteScalarAsync();
        if (value is null) throw new InvalidOperationException($"حساب با کد {code} یافت نشد.");
        return Convert.ToInt32(value);
    }
}
