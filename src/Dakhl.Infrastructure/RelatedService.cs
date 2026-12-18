using Dakhl.Application;
using Dakhl.Domain;
using System.Globalization;

namespace Dakhl.Infrastructure;

public sealed class RelatedService : IRelatedService
{
    private readonly SqliteDatabase _database;

    public RelatedService(SqliteDatabase database) => _database = database;

    public async Task<RelatedRecordsResult> GetAsync(string kind, int id)
    {
        var result = new RelatedRecordsResult();
        await using var c = await _database.OpenAsync();

        if (kind == "invoice")
        {
            var head = c.CreateCommand();
            head.CommandText = """
                SELECT i.*, p.name AS party_name FROM invoices i
                LEFT JOIN parties p ON p.id=i.party_id WHERE i.id=$id;
                """;
            head.Parameters.AddWithValue("$id", id);
            await using var h = await head.ExecuteReaderAsync();
            if (!await h.ReadAsync()) return result;
            var invoice = Mappers.Invoice(h);
            result.Title = "صورت‌حساب فاکتور " + FaText.Digits(invoice.Number);
            result.Subtitle = FaText.Digits($"{invoice.PartyNameOrWalkIn} · {invoice.TypeName} · {UiPersianDate(invoice.InvoiceDate)} · {invoice.PaymentTypeName}");
            Add(result, invoice.InvoiceDate, "فاکتور", invoice.Number, "مبلغ کل فاکتور",
                invoice.PartyName, invoice.Total, "", invoice.StatusName, null);
            await h.CloseAsync();

            var cash = c.CreateCommand();
            cash.CommandText = """
                SELECT i.invoice_date, i.number, COALESCE(cb.name, b.name, '') AS account_name,
                       a.id AS account_id, cp.amount, COALESCE(cp.description,'') AS description
                FROM invoice_cash_payments cp
                JOIN invoices i ON i.id=cp.invoice_id
                LEFT JOIN cashboxes cb ON cb.id=cp.cashbox_id
                LEFT JOIN banks b ON b.id=cp.bank_account_id
                LEFT JOIN accounts a ON a.id=COALESCE(cb.gl_account_id,b.gl_account_id)
                WHERE cp.invoice_id=$id ORDER BY cp.id;
                """;
            cash.Parameters.AddWithValue("$id", id);
            await using (var r = await cash.ExecuteReaderAsync())
                while (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "invoice_date"), "پرداخت نقدی", SqliteRead.Str(r, "number", ""),
                        SqliteRead.Str(r, "description", ""), "", SqliteRead.Money(r, "amount"), "ثبت شده",
                        SqliteRead.Str(r, "account_name", ""), SqliteRead.IntNull(r, "account_id"));

            var cheques = c.CreateCommand();
            cheques.CommandText = """
                SELECT COALESCE(ch.due_date,ch.issue_date) AS tx_date, ch.number, ch.bank_name,
                       a.id AS account_id, ch.amount, COALESCE(ch.description,'') AS description,
                       ch.direction, ch.status, p.name AS party_name
                FROM cheques ch
                LEFT JOIN banks b ON b.id=COALESCE(ch.deposit_bank_account_id,ch.bank_account_id)
                LEFT JOIN accounts a ON a.id=b.gl_account_id
                LEFT JOIN parties p ON p.id=ch.party_id
                WHERE ch.invoice_id=$id ORDER BY ch.id;
                """;
            cheques.Parameters.AddWithValue("$id", id);
            await using (var r = await cheques.ExecuteReaderAsync())
                while (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "tx_date"), "چک", SqliteRead.Str(r, "number", ""),
                        SqliteRead.Str(r, "description", ""), SqliteRead.Str(r, "party_name", ""),
                        SqliteRead.Money(r, "amount"), ChequeStatusName(SqliteRead.Int(r, "status")),
                        SqliteRead.Str(r, "bank_name", ""), SqliteRead.IntNull(r, "account_id"));

            var plans = c.CreateCommand();
            plans.CommandText = """
                SELECT ip.number AS plan_number, ins.due_date, ins.amount, ins.paid_amount, ins.status,
                       p.name AS party_name
                FROM installments ins
                JOIN installment_plans ip ON ip.id=ins.plan_id
                LEFT JOIN parties p ON p.id=ip.party_id
                WHERE ip.invoice_id=$id ORDER BY ins.sequence;
                """;
            plans.Parameters.AddWithValue("$id", id);
            await using (var r = await plans.ExecuteReaderAsync())
                while (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "due_date"), "قسط", SqliteRead.Str(r, "plan_number", ""),
                        "سررسید قسط", SqliteRead.Str(r, "party_name", ""), SqliteRead.Money(r, "amount"),
                        InstallmentStatusName(SqliteRead.Int(r, "status")), "", null);

            var txs = c.CreateCommand();
            txs.CommandText = """
                SELECT t.tx_date, t.number, t.type, COALESCE(cb.name,b.name,'') AS account_name,
                       a.id AS account_id, t.amount, COALESCE(t.description,'') AS description,
                       p.name AS party_name
                FROM cash_transactions t
                LEFT JOIN cashboxes cb ON cb.id=t.cashbox_id
                LEFT JOIN banks b ON b.id=t.bank_id
                LEFT JOIN accounts a ON a.id=COALESCE(cb.gl_account_id,b.gl_account_id)
                LEFT JOIN parties p ON p.id=t.party_id
                WHERE t.invoice_id=$id ORDER BY t.tx_date,t.id;
                """;
            txs.Parameters.AddWithValue("$id", id);
            await using (var r = await txs.ExecuteReaderAsync())
                while (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "tx_date"), CashTypeName(SqliteRead.Int(r, "type")),
                        SqliteRead.Str(r, "number", ""), SqliteRead.Str(r, "description", ""),
                        SqliteRead.Str(r, "party_name", ""), SqliteRead.Money(r, "amount"), "ثبت شده",
                        SqliteRead.Str(r, "account_name", ""), SqliteRead.IntNull(r, "account_id"));
        }
        else if (kind == "transaction")
        {
            var head = c.CreateCommand();
            head.CommandText = """
                SELECT t.*, COALESCE(cb.name,b.name,'') AS account_name,
                       COALESCE(cb.gl_account_id,b.gl_account_id) AS account_id, p.name AS party_name,
                       i.number AS invoice_number, cb.name AS cashbox_name,
                       CASE WHEN b.id IS NULL THEN '' ELSE b.bank_name || ' — ' || b.name END AS bank_display
                FROM cash_transactions t
                LEFT JOIN cashboxes cb ON cb.id=t.cashbox_id
                LEFT JOIN banks b ON b.id=t.bank_id
                LEFT JOIN parties p ON p.id=t.party_id
                LEFT JOIN invoices i ON i.id=t.invoice_id
                WHERE t.id=$id;
                """;
            head.Parameters.AddWithValue("$id", id);
            await using var h = await head.ExecuteReaderAsync();
            if (!await h.ReadAsync()) return result;
            var tx = Mappers.CashTransaction(h);
            var accountName = SqliteRead.Str(h, "account_name", "");
            var accountId = SqliteRead.IntNull(h, "account_id");
            result.Title = "صورت‌حساب تراکنش " + FaText.Digits(tx.Number);
            result.Subtitle = FaText.Digits($"{tx.TypeName} · {tx.PartyName} · {UiPersianDate(tx.TransactionDate)}");
            Add(result, tx.TransactionDate, tx.TypeName, tx.Number, tx.Description ?? "",
                tx.PartyName, tx.Amount, "ثبت شده", accountName, accountId);
            await h.CloseAsync();

            if (tx.InvoiceId is int invoiceId)
            {
                var inv = c.CreateCommand();
                inv.CommandText = "SELECT number, invoice_date, total, status, invoice_type FROM invoices WHERE id=$id";
                inv.Parameters.AddWithValue("$id", invoiceId);
                await using var r = await inv.ExecuteReaderAsync();
                if (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "invoice_date"), "فاکتور", SqliteRead.Str(r, "number", ""),
                        "فاکتور مرتبط", tx.PartyName, SqliteRead.Money(r, "total"),
                        InvoiceStatusName(SqliteRead.Int(r, "status")), "", null);
            }

            if (tx.ChequeId is int chequeId)
                await AddChequeAsync(c, result, chequeId);
            if (tx.InstallmentId is int installmentId)
                await AddInstallmentAsync(c, result, installmentId);
        }
        else if (kind == "cheque")
        {
            var head = c.CreateCommand();
            head.CommandText = """
                SELECT ch.*, p.name AS party_name, i.number AS invoice_number,
                       COALESCE(cb.name,b.name,'') AS account_name,
                       COALESCE(cb.gl_account_id,b.gl_account_id) AS account_id
                FROM cheques ch
                LEFT JOIN parties p ON p.id=ch.party_id
                LEFT JOIN invoices i ON i.id=ch.invoice_id
                LEFT JOIN banks b ON b.id=COALESCE(ch.deposit_bank_account_id,ch.bank_account_id)
                LEFT JOIN cashboxes cb ON 0=1
                WHERE ch.id=$id;
                """;
            head.Parameters.AddWithValue("$id", id);
            await using var h = await head.ExecuteReaderAsync();
            if (!await h.ReadAsync()) return result;
            var chq = Mappers.Cheque(h);
            var accountName = SqliteRead.Str(h, "account_name", "");
            var accountId = SqliteRead.IntNull(h, "account_id");
            result.Title = "صورت‌حساب چک " + FaText.Digits(chq.Number);
            result.Subtitle = FaText.Digits($"{chq.DirectionName} · {chq.PartyName} · {chq.BankName} · {UiPersianDate(chq.DueDate)}");
            Add(result, chq.DueDate, chq.DirectionName, chq.Number, chq.Description ?? "",
                chq.PartyName, chq.Amount, chq.StatusName, accountName, accountId);
            await h.CloseAsync();

            if (chq.InvoiceId is int invoiceId)
            {
                var inv = c.CreateCommand();
                inv.CommandText = "SELECT number, invoice_date, total, status FROM invoices WHERE id=$id";
                inv.Parameters.AddWithValue("$id", invoiceId);
                await using var r = await inv.ExecuteReaderAsync();
                if (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "invoice_date"), "فاکتور", SqliteRead.Str(r, "number", ""),
                        "فاکتور مرتبط", chq.PartyName, SqliteRead.Money(r, "total"),
                        InvoiceStatusName(SqliteRead.Int(r, "status")), "", null);
            }
            if (chq.InstallmentId is int installmentId)
                await AddInstallmentAsync(c, result, installmentId);
        }
        else if (kind == "installment")
        {
            var head = c.CreateCommand();
            head.CommandText = """
                SELECT ip.*, p.name AS party_name FROM installment_plans ip
                LEFT JOIN parties p ON p.id=ip.party_id WHERE ip.id=$id;
                """;
            head.Parameters.AddWithValue("$id", id);
            await using var h = await head.ExecuteReaderAsync();
            if (!await h.ReadAsync()) return result;
            var plan = Mappers.Plan(h);
            result.Title = "صورت‌حساب طرح اقساط " + FaText.Digits(plan.Number);
            result.Subtitle = FaText.Digits($"{plan.PartyName} · {plan.DirectionName} · {plan.StatusName}");
            Add(result, plan.StartDate, "طرح اقساط", plan.Number, "مبلغ کل طرح",
                plan.PartyName, plan.TotalAmount, plan.StatusName, "", null);
            await h.CloseAsync();

            var rows = c.CreateCommand();
            rows.CommandText = "SELECT * FROM installments WHERE plan_id=$id ORDER BY sequence";
            rows.Parameters.AddWithValue("$id", id);
            await using (var r = await rows.ExecuteReaderAsync())
                while (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "due_date"), "قسط",
                        SqliteRead.Str(r, "plan_number", plan.Number), "سررسید قسط",
                        plan.PartyName, SqliteRead.Money(r, "amount"),
                        InstallmentStatusName(SqliteRead.Int(r, "status")), "", null);

            if (plan.InvoiceId > 0)
            {
                var inv = c.CreateCommand();
                inv.CommandText = "SELECT number, invoice_date, total, status FROM invoices WHERE id=$id";
                inv.Parameters.AddWithValue("$id", plan.InvoiceId);
                await using var r = await inv.ExecuteReaderAsync();
                if (await r.ReadAsync())
                    Add(result, SqliteRead.Date(r, "invoice_date"), "فاکتور", SqliteRead.Str(r, "number", ""),
                        "فاکتور مرتبط", plan.PartyName, SqliteRead.Money(r, "total"),
                        InvoiceStatusName(SqliteRead.Int(r, "status")), "", null);
            }
        }

        return result;
    }

    private static async Task AddChequeAsync(SqliteConnection c, RelatedRecordsResult result, int id)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT ch.*, p.name AS party_name,
                   COALESCE(cb.name,b.name,'') AS account_name,
                   COALESCE(cb.gl_account_id,b.gl_account_id) AS account_id
            FROM cheques ch
            LEFT JOIN parties p ON p.id=ch.party_id
            LEFT JOIN banks b ON b.id=COALESCE(ch.deposit_bank_account_id,ch.bank_account_id)
            LEFT JOIN cashboxes cb ON 0=1
            WHERE ch.id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        if (await r.ReadAsync())
        {
            var chq = Mappers.Cheque(r);
            Add(result, chq.DueDate, "چک", chq.Number, chq.Description ?? "", chq.PartyName,
                chq.Amount, chq.StatusName, SqliteRead.Str(r, "account_name", ""),
                SqliteRead.IntNull(r, "account_id"));
        }
    }

    private static async Task AddInstallmentAsync(SqliteConnection c, RelatedRecordsResult result, int id)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT ins.*, ip.number AS plan_number, p.name AS party_name
            FROM installments ins
            JOIN installment_plans ip ON ip.id=ins.plan_id
            LEFT JOIN parties p ON p.id=ip.party_id
            WHERE ins.id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        await using var r = await cmd.ExecuteReaderAsync();
        if (await r.ReadAsync())
            Add(result, SqliteRead.Date(r, "due_date"), "قسط", SqliteRead.Str(r, "plan_number", ""),
                "سررسید قسط", SqliteRead.Str(r, "party_name", ""), SqliteRead.Money(r, "amount"),
                InstallmentStatusName(SqliteRead.Int(r, "status")), "", null);
    }

    private static void Add(RelatedRecordsResult result, DateTime date, string kind, string number,
        string description, string party, decimal amount, string status, string account, int? accountId)
    {
        result.Rows.Add(new RelatedRecordRow
        {
            Date = date,
            Kind = kind ?? "",
            Number = number ?? "",
            Description = description ?? "",
            PartyName = party ?? "",
            Amount = amount,
            StatusName = status ?? "",
            AccountName = account ?? "",
            AccountId = accountId
        });
    }

    private static string UiPersianDate(DateTime value) => FaText.Date(value);

    private static string CashTypeName(int type) => type switch
    {
        1 => "دریافت", 2 => "پرداخت", 3 => "انتقال", 4 => "واریز", 5 => "برداشت", _ => "تراکنش"
    };

    private static string ChequeStatusName(int status) => status switch
    {
        1 => "در جریان", 2 => "وصول شده", 3 => "برگشتی", 4 => "ابطال شده", _ => "-"
    };

    private static string InvoiceStatusName(int status) => status switch
    {
        0 => "پیش‌نویس", 1 => "ثبت شده", 2 => "لغو شده", _ => "-"
    };

    private static string InstallmentStatusName(int status) => status switch
    {
        1 => "پرداخت نشده", 2 => "پرداخت جزئی", 3 => "پرداخت شده", 4 => "معوق",
        5 => "در انتظار چک", 6 => "لغو شده", _ => "-"
    };
}
