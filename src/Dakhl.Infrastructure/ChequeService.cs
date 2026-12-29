using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class ChequeService : IChequeService
{
    private readonly SqliteDatabase _database;

    public ChequeService(SqliteDatabase database) => _database = database;

    public async Task<List<Cheque>> GetAllAsync(ChequeDirection? direction = null, ChequeStatus? status = null, string? search = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT ch.*, p.name AS party_name, i.number AS invoice_number
            FROM cheques ch
            LEFT JOIN parties p ON p.id = ch.party_id
            LEFT JOIN invoices i ON i.id = ch.invoice_id
            WHERE ($direction IS NULL OR ch.direction = $direction)
              AND ($status IS NULL OR ch.status = $status)
              AND ($search = '' OR ch.number LIKE '%' || $search || '%' OR ch.bank_name LIKE '%' || $search || '%'
                   OR p.name LIKE '%' || $search || '%' OR COALESCE(ch.serial,'') LIKE '%' || $search || '%'
                   OR COALESCE(ch.sayad_id,'') LIKE '%' || $search || '%')
            ORDER BY ch.due_date, ch.id DESC;
            """;
        cmd.Parameters.AddWithValue("$direction", direction is null ? DBNull.Value : (int)direction.Value);
        cmd.Parameters.AddWithValue("$status", status is null ? DBNull.Value : (int)status.Value);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<Cheque>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Cheque(r));
        return list;
    }

    public async Task<ChequeSummary> GetSummaryAsync()
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
              COALESCE(SUM(CASE WHEN status=1 AND direction=1 THEN 1 ELSE 0 END),0) AS recv_count,
              COALESCE(SUM(CASE WHEN status=1 AND direction=1 THEN amount ELSE 0 END),0) AS recv_amount,
              COALESCE(SUM(CASE WHEN status=1 AND direction=2 THEN 1 ELSE 0 END),0) AS pay_count,
              COALESCE(SUM(CASE WHEN status=1 AND direction=2 THEN amount ELSE 0 END),0) AS pay_amount,
              COALESCE(SUM(CASE WHEN status=1 AND date(due_date)<date('now','localtime') THEN 1 ELSE 0 END),0) AS overdue_count,
              COALESCE(SUM(CASE WHEN status=2 THEN amount ELSE 0 END),0) AS cleared_amount
            FROM cheques;
            """;
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return new ChequeSummary
        {
            ReceivedPendingCount = SqliteRead.Int(r, "recv_count"),
            ReceivedPendingAmount = SqliteRead.Money(r, "recv_amount"),
            IssuedPendingCount = SqliteRead.Int(r, "pay_count"),
            IssuedPendingAmount = SqliteRead.Money(r, "pay_amount"),
            OverdueCount = SqliteRead.Int(r, "overdue_count"),
            ClearedAmount = SqliteRead.Money(r, "cleared_amount")
        };
    }

    public async Task<ServiceResult<int>> SaveManualAsync(Cheque cheque)
    {
        if (!AccessSession.Can(Permission.ManageCheques)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(cheque.Number)) return ServiceResult<int>.Fail("شماره چک الزامی است.");
        if (string.IsNullOrWhiteSpace(cheque.BankName)) return ServiceResult<int>.Fail("نام بانک الزامی است.");
        if (cheque.Amount <= 0) return ServiceResult<int>.Fail("مبلغ چک باید بزرگ‌تر از صفر باشد.");
        if (cheque.PartyId is null or 0) return ServiceResult<int>.Fail("طرف حساب چک را انتخاب کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO cheques(number, serial, sayad_id, direction, status, party_id, bank_name, account_number,
                amount, issue_date, due_date, invoice_id, installment_id, bank_account_id, description,
                journal_entry_id, settlement_journal_id, created_at, settled_at, is_guarantee, settled_amount)
            VALUES($number, $serial, $sayad, $direction, 1, $party, $bank, $account, $amount, $issue, $due,
                $invoice, $installment, $bankAccount, $desc, NULL, NULL, $created, NULL, $isGuarantee, 0);
            SELECT last_insert_rowid();
            """;
        cmd.Parameters.AddWithValue("$number", cheque.Number.Trim());
        cmd.Parameters.AddWithValue("$serial", (object?)cheque.Serial ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sayad", string.IsNullOrWhiteSpace(cheque.SayadId) ? DBNull.Value : cheque.SayadId.Trim());
        cmd.Parameters.AddWithValue("$direction", (int)cheque.Direction);
        cmd.Parameters.AddWithValue("$party", cheque.PartyId);
        cmd.Parameters.AddWithValue("$bank", cheque.BankName.Trim());
        cmd.Parameters.AddWithValue("$account", (object?)cheque.AccountNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$amount", Money.Param(cheque.Amount));
        cmd.Parameters.AddWithValue("$issue", SqliteRead.Iso(cheque.IssueDate));
        cmd.Parameters.AddWithValue("$due", SqliteRead.Iso(cheque.DueDate));
        cmd.Parameters.AddWithValue("$invoice", (object?)cheque.InvoiceId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$installment", (object?)cheque.InstallmentId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$bankAccount", (object?)cheque.BankAccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$desc", (object?)cheque.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        cmd.Parameters.AddWithValue("$isGuarantee", cheque.IsGuarantee ? 1 : 0);
        var id = Convert.ToInt32(await cmd.ExecuteScalarAsync());

        if (cheque.InstallmentId is > 0)
        {
            var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "UPDATE installments SET status=5, cheque_id=$cheque WHERE id=$id AND status IN (1,2,4)";
            ins.Parameters.AddWithValue("$cheque", id);
            ins.Parameters.AddWithValue("$id", cheque.InstallmentId.Value);
            await ins.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(id);
    }

    public async Task<ServiceResult> ClearAsync(int chequeId, int bankAccountId, DateTime date, decimal? amount = null)
    {
        if (!AccessSession.Can(Permission.ManageCheques)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        Cheque? cheque = null;
        var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = """
            SELECT ch.*, p.name AS party_name, i.number AS invoice_number
            FROM cheques ch LEFT JOIN parties p ON p.id=ch.party_id
            LEFT JOIN invoices i ON i.id=ch.invoice_id WHERE ch.id=$id;
            """;
        q.Parameters.AddWithValue("$id", chequeId);
        await using (var r = await q.ExecuteReaderAsync())
        {
            if (await r.ReadAsync()) cheque = Mappers.Cheque(r);
        }
        if (cheque is null) return ServiceResult.Fail("چک پیدا نشد.");
        if (cheque.Status != ChequeStatus.Pending) return ServiceResult.Fail("فقط چک در انتظار وصول قابل وصول است.");
        if (cheque.PartyId is null) return ServiceResult.Fail("طرف حساب چک مشخص نیست.");

        var settleAmount = Math.Round(amount ?? cheque.RemainingAmount, 2);
        if (settleAmount <= 0) return ServiceResult.Fail("مبلغ وصول باید بزرگتر از صفر باشد.");
        if (settleAmount > cheque.RemainingAmount + 0.009m) return ServiceResult.Fail("مبلغ وصول از مانده چک بیشتر است.");

        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, null, bankAccountId);
        if (account is null) return ServiceResult.Fail("حساب مقصد پیدا نشد یا نامعتبر است.");

        var isFinal = settleAmount >= cheque.RemainingAmount - 0.009m;
        var description = $"{(cheque.Direction == ChequeDirection.Received ? "وصول" : "پرداخت")} {(isFinal ? "چک" : "بخشی از چک")} شماره {cheque.Number} - {cheque.PartyName}";
        (int TxId, int JournalId) result;
        if (cheque.Direction == ChequeDirection.Received)
            result = await TreasuryWriter.ReceiveAsync(c, tx, date, cheque.PartyId.Value, settleAmount,
                account, cheque.InvoiceId, cheque.Id, cheque.InstallmentId, description, JournalSource.Cheque, cheque.Id);
        else
            result = await TreasuryWriter.PayAsync(c, tx, date, cheque.PartyId.Value, settleAmount,
                account, cheque.InvoiceId, cheque.Id, cheque.InstallmentId, description, JournalSource.Cheque, cheque.Id);

        if (cheque.InstallmentId is > 0 && isFinal)
        {
            var ins = c.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                UPDATE installments SET paid_amount=amount, status=3, paid_date=$date,
                    journal_entry_id=$journal, cheque_id=$cheque WHERE id=$id;
                """;
            ins.Parameters.AddWithValue("$date", SqliteRead.Iso(date));
            ins.Parameters.AddWithValue("$journal", result.JournalId);
            ins.Parameters.AddWithValue("$cheque", cheque.Id);
            ins.Parameters.AddWithValue("$id", cheque.InstallmentId.Value);
            await ins.ExecuteNonQueryAsync();

            var planCheck = c.CreateCommand();
            planCheck.Transaction = tx;
            planCheck.CommandText = """
                UPDATE installment_plans SET status=2
                WHERE id=(SELECT plan_id FROM installments WHERE id=$id)
                  AND NOT EXISTS (SELECT 1 FROM installments WHERE plan_id=installment_plans.id AND status NOT IN (3,6));
                """;
            planCheck.Parameters.AddWithValue("$id", cheque.InstallmentId.Value);
            await planCheck.ExecuteNonQueryAsync();
        }

        if (cheque.InvoiceId is > 0)
        {
            var updateInvoice = c.CreateCommand();
            updateInvoice.Transaction = tx;
            updateInvoice.CommandText = """
                UPDATE invoices SET paid_amount = MIN(total, paid_amount + $amount) WHERE id=$id;
                """;
            updateInvoice.Parameters.AddWithValue("$amount", Money.Param(settleAmount));
            updateInvoice.Parameters.AddWithValue("$id", cheque.InvoiceId.Value);
            await updateInvoice.ExecuteNonQueryAsync();
        }

        var newSettled = Math.Round(cheque.SettledAmount + settleAmount, 2);
        var final = newSettled >= cheque.Amount - 0.009m;
        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE cheques SET status=$status, settlement_journal_id=$journal, settled_at=$date,
                bank_account_id=$bank, settled_amount=$settled WHERE id=$id;
            """;
        update.Parameters.AddWithValue("$status", final ? 2 : 1);
        update.Parameters.AddWithValue("$journal", result.JournalId);
        update.Parameters.AddWithValue("$date", SqliteRead.Iso(date));
        update.Parameters.AddWithValue("$bank", bankAccountId);
        update.Parameters.AddWithValue("$settled", Money.Param(newSettled));
        update.Parameters.AddWithValue("$id", cheque.Id);
        await update.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> BounceAsync(int chequeId, string? reason = null)
    {
        if (!AccessSession.Can(Permission.ManageCheques)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE cheques SET status=3, description=COALESCE(description,'') || $reason
            WHERE id=$id AND status=1;
            """;
        cmd.Parameters.AddWithValue("$reason", string.IsNullOrWhiteSpace(reason) ? "" : " — علت برگشت: " + reason);
        cmd.Parameters.AddWithValue("$id", chequeId);
        var affected = await cmd.ExecuteNonQueryAsync();
        if (affected == 0) return ServiceResult.Fail("فقط چک در جریان قابل برگشت است.");

        var ins = c.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = "UPDATE installments SET status=CASE WHEN date(due_date)<date('now','localtime') THEN 4 ELSE 1 END, cheque_id=NULL WHERE cheque_id=$id AND status=5";
        ins.Parameters.AddWithValue("$id", chequeId);
        await ins.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<int>> UpdateManualAsync(Cheque cheque)
    {
        if (!AccessSession.Can(Permission.ManageCheques)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (cheque.Id <= 0) return ServiceResult<int>.Fail("چک یافت نشد.");
        if (string.IsNullOrWhiteSpace(cheque.Number)) return ServiceResult<int>.Fail("شماره چک الزامی است.");
        if (string.IsNullOrWhiteSpace(cheque.BankName)) return ServiceResult<int>.Fail("نام بانک الزامی است.");
        if (cheque.Amount <= 0) return ServiceResult<int>.Fail("مبلغ چک باید بزرگ‌تر از صفر باشد.");
        if (cheque.PartyId is null or 0) return ServiceResult<int>.Fail("طرف حساب چک را انتخاب کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var check = c.CreateCommand();
        check.Transaction = tx;
        check.CommandText = "SELECT status, invoice_id, installment_id, settlement_journal_id FROM cheques WHERE id=$id";
        check.Parameters.AddWithValue("$id", cheque.Id);
        int status = 0;
        await using (var r = await check.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return ServiceResult<int>.Fail("چک یافت نشد.");
            status = SqliteRead.Int(r, "status");
            if (SqliteRead.IntNull(r, "invoice_id") is not null || SqliteRead.IntNull(r, "installment_id") is not null)
                return ServiceResult<int>.Fail("چک مرتبط با فاکتور یا قسط قابل ویرایش نیست.");
            if (SqliteRead.IntNull(r, "settlement_journal_id") is not null)
                return ServiceResult<int>.Fail("چک وصول‌شده قابل ویرایش نیست.");
        }
        if (status != 1) return ServiceResult<int>.Fail("فقط چک در جریان قابل ویرایش است.");

        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            UPDATE cheques SET number=$number, serial=$serial, sayad_id=$sayad, direction=$direction, party_id=$party,
                bank_name=$bank, account_number=$account, amount=$amount, issue_date=$issue, due_date=$due,
                bank_account_id=$bankAccount, description=$desc, is_guarantee=$isGuarantee WHERE id=$id;
            """;
        cmd.Parameters.AddWithValue("$number", cheque.Number.Trim());
        cmd.Parameters.AddWithValue("$serial", (object?)cheque.Serial ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$sayad", string.IsNullOrWhiteSpace(cheque.SayadId) ? DBNull.Value : cheque.SayadId.Trim());
        cmd.Parameters.AddWithValue("$direction", (int)cheque.Direction);
        cmd.Parameters.AddWithValue("$party", cheque.PartyId);
        cmd.Parameters.AddWithValue("$bank", cheque.BankName.Trim());
        cmd.Parameters.AddWithValue("$account", (object?)cheque.AccountNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$amount", Money.Param(cheque.Amount));
        cmd.Parameters.AddWithValue("$issue", SqliteRead.Iso(cheque.IssueDate));
        cmd.Parameters.AddWithValue("$due", SqliteRead.Iso(cheque.DueDate));
        cmd.Parameters.AddWithValue("$bankAccount", (object?)cheque.BankAccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$desc", (object?)cheque.Description ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$isGuarantee", cheque.IsGuarantee ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", cheque.Id);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult<int>.Ok(cheque.Id);
    }

    public async Task<ServiceResult> DeleteAsync(int chequeId)
    {
        if (!AccessSession.Can(Permission.ManageCheques)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            DELETE FROM cheques WHERE id=$id AND status=1
              AND invoice_id IS NULL AND installment_id IS NULL AND settlement_journal_id IS NULL;
            """;
        cmd.Parameters.AddWithValue("$id", chequeId);
        if (await cmd.ExecuteNonQueryAsync() == 0)
            return ServiceResult.Fail("فقط چک در جریان و بدون ارتباط با فاکتور/قسط قابل حذف است.");
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CancelAsync(int chequeId)
    {
        if (!AccessSession.Can(Permission.ManageCheques)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "UPDATE cheques SET status=4 WHERE id=$id AND status=1";
        cmd.Parameters.AddWithValue("$id", chequeId);
        var affected = await cmd.ExecuteNonQueryAsync();
        if (affected == 0) return ServiceResult.Fail("فقط چک در جریان قابل ابطال است.");

        var ins = c.CreateCommand();
        ins.Transaction = tx;
        ins.CommandText = "UPDATE installments SET status=CASE WHEN date(due_date)<date('now','localtime') THEN 4 ELSE 1 END, cheque_id=NULL WHERE cheque_id=$id AND status=5";
        ins.Parameters.AddWithValue("$id", chequeId);
        await ins.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }
}
