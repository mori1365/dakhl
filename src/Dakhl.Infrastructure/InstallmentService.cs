using Dakhl.Application;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class InstallmentService : IInstallmentService
{
    private readonly SqliteDatabase _database;

    public InstallmentService(SqliteDatabase database) => _database = database;

    public async Task<List<InstallmentPlan>> GetPlansAsync(string? search = null)
    {
        await using var c = await _database.OpenAsync();
        await RefreshOverdueAsync(c);
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT pl.*, p.name AS party_name, i.number AS invoice_number
            FROM installment_plans pl
            JOIN parties p ON p.id=pl.party_id
            JOIN invoices i ON i.id=pl.invoice_id
            WHERE ($search = '' OR pl.number LIKE '%' || $search || '%' OR p.name LIKE '%' || $search || '%'
                   OR i.number LIKE '%' || $search || '%')
            ORDER BY pl.status, pl.created_at DESC;
            """;
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var plans = new List<InstallmentPlan>();
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync()) plans.Add(Mappers.Plan(r));
        }
        if (plans.Count == 0) return plans;

        var ids = string.Join(",", plans.Select(x => x.Id));
        var inst = c.CreateCommand();
        inst.CommandText = $"SELECT * FROM installments WHERE plan_id IN ({ids}) ORDER BY plan_id, sequence";
        var map = plans.ToDictionary(x => x.Id);
        await using var ir = await inst.ExecuteReaderAsync();
        while (await ir.ReadAsync())
        {
            var planId = SqliteRead.Int(ir, "plan_id");
            if (map.TryGetValue(planId, out var plan))
                plan.Installments.Add(Mappers.Installment(ir));
        }
        return plans;
    }

    public async Task<InstallmentPlan?> GetPlanAsync(int id)
    {
        var plans = await GetPlansAsync();
        return plans.FirstOrDefault(x => x.Id == id);
    }

    public async Task<List<Installment>> GetInstallmentsAsync(int planId)
    {
        await using var c = await _database.OpenAsync();
        await RefreshOverdueAsync(c);
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT * FROM installments WHERE plan_id=$id ORDER BY sequence";
        cmd.Parameters.AddWithValue("$id", planId);
        var list = new List<Installment>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Installment(r));
        return list;
    }

    public async Task<InstallmentSummary> GetSummaryAsync()
    {
        await using var c = await _database.OpenAsync();
        await RefreshOverdueAsync(c);
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT
              COALESCE(SUM(CASE WHEN pl.direction=1 THEN (pl.total_amount - pl.down_payment -
                  COALESCE((SELECT SUM(i2.paid_amount) FROM installments i2 WHERE i2.plan_id=pl.id),0)) ELSE 0 END),0) AS remaining,
              COALESCE(SUM(CASE WHEN pl.direction=1 AND i.status=4 THEN i.amount - i.paid_amount ELSE 0 END),0) AS overdue,
              COALESCE(SUM(CASE WHEN pl.status=1 THEN 1 ELSE 0 END),0) AS active_plans,
              COALESCE(SUM(CASE WHEN i.status=3 THEN 1 ELSE 0 END),0) AS paid_count,
              COALESCE(SUM(CASE WHEN i.status IN (1,2,4,5) THEN 1 ELSE 0 END),0) AS pending_count
            FROM installment_plans pl LEFT JOIN installments i ON i.plan_id=pl.id;
            """;
        await using var r = await cmd.ExecuteReaderAsync();
        await r.ReadAsync();
        return new InstallmentSummary
        {
            TotalReceivable = SqliteRead.Money(r, "remaining"),
            OverdueAmount = SqliteRead.Money(r, "overdue"),
            ActivePlans = SqliteRead.Int(r, "active_plans"),
            PaidInstallments = SqliteRead.Int(r, "paid_count"),
            PendingInstallments = SqliteRead.Int(r, "pending_count")
        };
    }

    public async Task<ServiceResult> PayAsync(int installmentId, PaymentMethod method, int? cashboxId,
        int? bankAccountId, DateTime date, string? chequeNumber = null, string? chequeBank = null, string? chequeSerial = null)
    {
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        int planId;
        int partyId;
        int invoiceId;
        int sequence;
        decimal amount;
        ChequeDirection direction;
        InstallmentStatus status;
        var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = """
            SELECT i.id, i.plan_id, i.sequence, i.amount, i.paid_amount, i.status, pl.party_id,
                   pl.invoice_id, pl.direction
            FROM installments i JOIN installment_plans pl ON pl.id=i.plan_id WHERE i.id=$id;
            """;
        q.Parameters.AddWithValue("$id", installmentId);
        await using (var r = await q.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return ServiceResult.Fail("قسط یافت نشد.");
            planId = SqliteRead.Int(r, "plan_id");
            partyId = SqliteRead.Int(r, "party_id");
            invoiceId = SqliteRead.Int(r, "invoice_id");
            sequence = SqliteRead.Int(r, "sequence");
            amount = SqliteRead.Money(r, "amount") - SqliteRead.Money(r, "paid_amount");
            direction = (ChequeDirection)SqliteRead.Int(r, "direction");
            status = (InstallmentStatus)SqliteRead.Int(r, "status");
        }
        if (amount <= 0) return ServiceResult.Fail("این قسط قبلاً تسویه شده است.");
        if (status is InstallmentStatus.Paid or InstallmentStatus.Cancelled or InstallmentStatus.ChequePending)
            return ServiceResult.Fail("وضعیت این قسط اجازه پرداخت مجدد را نمی‌دهد.");

        if (method == PaymentMethod.Cheque)
        {
            if (string.IsNullOrWhiteSpace(chequeNumber) || string.IsNullOrWhiteSpace(chequeBank))
                return ServiceResult.Fail("شماره چک و نام بانک الزامی است.");
            var insert = c.CreateCommand();
            insert.Transaction = tx;
            insert.CommandText = """
                INSERT INTO cheques(number, serial, direction, status, party_id, bank_name, account_number,
                    amount, issue_date, due_date, invoice_id, installment_id, bank_account_id, description,
                    journal_entry_id, settlement_journal_id, created_at, settled_at)
                VALUES($number, $serial, $direction, 1, $party, $bank, NULL, $amount, $date, $due,
                    $invoice, $installment, NULL, $desc, NULL, NULL, $created, NULL);
                SELECT last_insert_rowid();
                """;
            insert.Parameters.AddWithValue("$number", chequeNumber.Trim());
            insert.Parameters.AddWithValue("$serial", (object?)chequeSerial ?? DBNull.Value);
            insert.Parameters.AddWithValue("$direction", (int)direction);
            insert.Parameters.AddWithValue("$party", partyId);
            insert.Parameters.AddWithValue("$bank", chequeBank.Trim());
            insert.Parameters.AddWithValue("$amount", Money.Param(amount));
            insert.Parameters.AddWithValue("$date", SqliteRead.Iso(date));
            insert.Parameters.AddWithValue("$due", SqliteRead.Iso(date));
            insert.Parameters.AddWithValue("$invoice", invoiceId);
            insert.Parameters.AddWithValue("$installment", installmentId);
            insert.Parameters.AddWithValue("$desc", $"چک قسط شماره {sequence}");
            insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            var chequeId = Convert.ToInt32(await insert.ExecuteScalarAsync());

            var update = c.CreateCommand();
            update.Transaction = tx;
            update.CommandText = "UPDATE installments SET status=5, cheque_id=$cheque WHERE id=$id";
            update.Parameters.AddWithValue("$cheque", chequeId);
            update.Parameters.AddWithValue("$id", installmentId);
            await update.ExecuteNonQueryAsync();
            await tx.CommitAsync();
            return ServiceResult.Ok();
        }

        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, cashboxId, bankAccountId);
        if (account is null) return ServiceResult.Fail("صندوق یا حساب بانکی را انتخاب کنید.");

        var description = $"پرداخت قسط شماره {sequence} — طرح {planId}";
        (int TxId, int JournalId) result;
        if (direction == ChequeDirection.Received)
            result = await TreasuryWriter.ReceiveAsync(c, tx, date, partyId, amount, account, invoiceId,
                null, installmentId, description, JournalSource.Installment, planId);
        else
            result = await TreasuryWriter.PayAsync(c, tx, date, partyId, amount, account, invoiceId,
                null, installmentId, description, JournalSource.Installment, planId);

        var paid = c.CreateCommand();
        paid.Transaction = tx;
        paid.CommandText = """
            UPDATE installments SET paid_amount=amount, status=3, paid_date=$date, journal_entry_id=$journal
            WHERE id=$id;
            UPDATE invoices SET paid_amount=MIN(total, paid_amount + $amount) WHERE id=$invoice;
            """;
        paid.Parameters.AddWithValue("$date", SqliteRead.Iso(date));
        paid.Parameters.AddWithValue("$journal", result.JournalId);
        paid.Parameters.AddWithValue("$id", installmentId);
        paid.Parameters.AddWithValue("$amount", Money.Param(amount));
        paid.Parameters.AddWithValue("$invoice", invoiceId);
        await paid.ExecuteNonQueryAsync();

        var complete = c.CreateCommand();
        complete.Transaction = tx;
        complete.CommandText = """
            UPDATE installment_plans SET status=2
            WHERE id=$plan AND NOT EXISTS (
                SELECT 1 FROM installments WHERE plan_id=$plan AND status NOT IN (3,6));
            """;
        complete.Parameters.AddWithValue("$plan", planId);
        await complete.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> RescheduleAsync(int planId, DateTime startDate, int count)
    {
        if (count is < 1 or > 120) return ServiceResult.Fail("تعداد اقساط باید بین ۱ تا ۱۲۰ باشد.");
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        decimal financed;
        int status;
        var head = c.CreateCommand();
        head.Transaction = tx;
        head.CommandText = "SELECT financed_amount, status FROM installment_plans WHERE id=$id";
        head.Parameters.AddWithValue("$id", planId);
        await using (var r = await head.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return ServiceResult.Fail("طرح اقساط یافت نشد.");
            financed = SqliteRead.Money(r, "financed_amount");
            status = SqliteRead.Int(r, "status");
        }
        if (status != 1) return ServiceResult.Fail("فقط طرح اقساط فعال قابل ویرایش زمان‌بندی است.");
        if (financed <= 0) return ServiceResult.Fail("مبلغ تأمین‌شده طرح نامعتبر است.");

        var used = c.CreateCommand();
        used.Transaction = tx;
        used.CommandText = """
            SELECT COUNT(*) FROM installments WHERE plan_id=$plan AND (paid_amount > 0.009 OR status IN (3,5));
            """;
        used.Parameters.AddWithValue("$plan", planId);
        if (Convert.ToInt32(await used.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("برای طرح دارای قسط پرداخت‌شده یا چک، زمان‌بندی قابل تغییر نیست.");

        var linkedCheques = c.CreateCommand();
        linkedCheques.Transaction = tx;
        linkedCheques.CommandText = "SELECT COUNT(*) FROM cheques WHERE installment_id IN (SELECT id FROM installments WHERE plan_id=$plan)";
        linkedCheques.Parameters.AddWithValue("$plan", planId);
        if (Convert.ToInt32(await linkedCheques.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("برای طرح دارای چک، زمان‌بندی قابل تغییر نیست.");

        var delete = c.CreateCommand();
        delete.Transaction = tx;
        delete.CommandText = "DELETE FROM installments WHERE plan_id=$plan";
        delete.Parameters.AddWithValue("$plan", planId);
        await delete.ExecuteNonQueryAsync();

        var per = Math.Round(financed / count, 2);
        var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO installments(plan_id, sequence, due_date, amount, paid_amount, status,
                paid_date, cheque_id, journal_entry_id)
            VALUES($plan, $sequence, $due, $amount, 0, 1, NULL, NULL, NULL);
            """;
        for (var i = 0; i < count; i++)
        {
            var amount = i == count - 1 ? financed - per * (count - 1) : per;
            insert.Parameters.Clear();
            insert.Parameters.AddWithValue("$plan", planId);
            insert.Parameters.AddWithValue("$sequence", i + 1);
            insert.Parameters.AddWithValue("$due", SqliteRead.Iso(PersianDateUtil.AddMonths(startDate, i)));
            insert.Parameters.AddWithValue("$amount", Money.Param(amount));
            await insert.ExecuteNonQueryAsync();
        }

        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = "UPDATE installment_plans SET start_date=$start, installment_count=$count WHERE id=$id";
        update.Parameters.AddWithValue("$start", SqliteRead.Iso(startDate));
        update.Parameters.AddWithValue("$count", count);
        update.Parameters.AddWithValue("$id", planId);
        await update.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CancelPlanAsync(int planId)
    {
        await using var c = await _database.OpenAsync();
        var paid = c.CreateCommand();
        paid.CommandText = "SELECT COALESCE(SUM(paid_amount),0) FROM installments WHERE plan_id=$id";
        paid.Parameters.AddWithValue("$id", planId);
        if (Money.FromScalar(await paid.ExecuteScalarAsync()) > 0.009m)
            return ServiceResult.Fail("طرح دارای قسط پرداخت‌شده است و قابل لغو نیست.");
        var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE installment_plans SET status=3 WHERE id=$id; UPDATE installments SET status=6 WHERE plan_id=$id;";
        cmd.Parameters.AddWithValue("$id", planId);
        await cmd.ExecuteNonQueryAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeletePlanAsync(int planId)
    {
        await using var c = await _database.OpenAsync();
        var plan = c.CreateCommand();
        plan.CommandText = "SELECT down_payment FROM installment_plans WHERE id=$id";
        plan.Parameters.AddWithValue("$id", planId);
        var down = Money.FromScalar(await plan.ExecuteScalarAsync());
        var paid = c.CreateCommand();
        paid.CommandText = "SELECT COALESCE(SUM(paid_amount),0) FROM installments WHERE plan_id=$id";
        paid.Parameters.AddWithValue("$id", planId);
        var paidAmount = Money.FromScalar(await paid.ExecuteScalarAsync());
        if (down > 0.009m || paidAmount > 0.009m)
            return ServiceResult.Fail("طرح دارای پیش‌پرداخت یا قسط پرداخت‌شده است و قابل حذف نیست.");

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        foreach (var sql in new[] { "DELETE FROM installments WHERE plan_id=$id", "DELETE FROM installment_plans WHERE id=$id" })
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("$id", planId);
            await cmd.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    private static async Task RefreshOverdueAsync(SqliteConnection c)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            UPDATE installments SET status=4
            WHERE status IN (1,2) AND date(due_date) < date('now','localtime');
            """;
        await cmd.ExecuteNonQueryAsync();
    }
}
