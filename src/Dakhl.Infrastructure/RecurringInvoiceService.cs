using Dakhl.Application;
using Dakhl.Domain;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class RecurringInvoiceService : IRecurringInvoiceService
{
    private readonly SqliteDatabase _database;
    private readonly IInvoiceService _invoices;

    public RecurringInvoiceService(SqliteDatabase database, IInvoiceService invoices)
    {
        _database = database;
        _invoices = invoices;
    }

    public async Task<List<RecurringInvoice>> GetAllAsync()
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT r.*, p.name AS party_name
            FROM recurring_invoices r JOIN parties p ON p.id = r.party_id
            ORDER BY r.is_active DESC, r.next_date, r.id;
            """;
        var list = new List<RecurringInvoice>();
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync()) list.Add(MapHeader(r));
        }
        foreach (var template in list)
            template.Lines = await LoadLinesAsync(c, template.Id);
        return list;
    }

    public async Task<RecurringInvoice?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT r.*, p.name AS party_name
            FROM recurring_invoices r JOIN parties p ON p.id = r.party_id
            WHERE r.id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        RecurringInvoice? template = null;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (await r.ReadAsync()) template = MapHeader(r);
        }
        if (template is null) return null;
        template.Lines = await LoadLinesAsync(c, template.Id);
        return template;
    }

    public async Task<ServiceResult<int>> CreateFromInvoiceAsync(int invoiceId, int intervalMonths = 1, DateTime? firstDate = null)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (intervalMonths < 1) return ServiceResult<int>.Fail("فاصله تکرار باید حداقل یک ماه باشد.");
        var invoice = await _invoices.GetByIdAsync(invoiceId);
        if (invoice is null) return ServiceResult<int>.Fail("فاکتور یافت نشد.");
        if (invoice.Type is not (InvoiceType.Sale or InvoiceType.Purchase))
            return ServiceResult<int>.Fail("فقط فاکتور فروش یا خرید را می‌توان به‌صورت تکرارشونده ثبت کرد.");
        if (invoice.Status == InvoiceStatus.Cancelled)
            return ServiceResult<int>.Fail("فاکتور لغو شده قابل تکرار نیست.");

        var first = (firstDate ?? PersianDateUtil.AddMonths(DateTime.Today, intervalMonths)).Date;
        var title = string.IsNullOrWhiteSpace(invoice.Description)
            ? $"{invoice.TypeName} تکرارشونده — {invoice.PartyNameOrWalkIn}"
            : invoice.Description!.Trim();

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO recurring_invoices(title, source_invoice_id, party_id, invoice_type, description,
                interval_months, next_date, is_active, created_at)
            VALUES($title, $source, $party, $type, $desc, $interval, $next, 1, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$title", title);
        insert.Parameters.AddWithValue("$source", invoice.Id);
        insert.Parameters.AddWithValue("$party", invoice.PartyId);
        insert.Parameters.AddWithValue("$type", (int)invoice.Type);
        insert.Parameters.AddWithValue("$desc", (object?)invoice.Description ?? DBNull.Value);
        insert.Parameters.AddWithValue("$interval", intervalMonths);
        insert.Parameters.AddWithValue("$next", SqliteRead.Iso(first));
        insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        var id = Convert.ToInt32(await insert.ExecuteScalarAsync());

        foreach (var line in invoice.Lines)
            await InsertLineAsync(c, tx, id, line.ProductId, line.Description, line.Quantity,
                line.UnitPrice, line.Discount, line.TaxRate, line.AccountId);

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(id);
    }

    public async Task<ServiceResult> SaveAsync(RecurringInvoice template)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (template.Id <= 0) return ServiceResult.Fail("قالب تکرار یافت نشد.");
        if (string.IsNullOrWhiteSpace(template.Title)) return ServiceResult.Fail("عنوان الگو را وارد کنید.");
        if (template.IntervalMonths < 1) return ServiceResult.Fail("فاصله تکرار باید حداقل یک ماه باشد.");
        if (template.NextDate == default) return ServiceResult.Fail("تاریخ اجرای بعدی را انتخاب کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE recurring_invoices
            SET title=$title, interval_months=$interval, next_date=$next, is_active=$active, last_error=NULL
            WHERE id=$id;
            """;
        update.Parameters.AddWithValue("$title", template.Title.Trim());
        update.Parameters.AddWithValue("$interval", template.IntervalMonths);
        update.Parameters.AddWithValue("$next", SqliteRead.Iso(template.NextDate.Date));
        update.Parameters.AddWithValue("$active", template.IsActive ? 1 : 0);
        update.Parameters.AddWithValue("$id", template.Id);
        if (await update.ExecuteNonQueryAsync() == 0) return ServiceResult.Fail("قالب تکرار یافت نشد.");
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> SetActiveAsync(int id, bool active)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = active
            ? "UPDATE recurring_invoices SET is_active=1, last_error=NULL WHERE id=$id;"
            : "UPDATE recurring_invoices SET is_active=0 WHERE id=$id;";
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteNonQueryAsync() == 0
            ? ServiceResult.Fail("قالب تکرار یافت نشد.")
            : ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var lines = c.CreateCommand();
        lines.Transaction = tx;
        lines.CommandText = "DELETE FROM recurring_invoice_lines WHERE recurring_id=$id;";
        lines.Parameters.AddWithValue("$id", id);
        await lines.ExecuteNonQueryAsync();
        var header = c.CreateCommand();
        header.Transaction = tx;
        header.CommandText = "DELETE FROM recurring_invoices WHERE id=$id;";
        header.Parameters.AddWithValue("$id", id);
        if (await header.ExecuteNonQueryAsync() == 0) return ServiceResult.Fail("قالب تکرار یافت نشد.");
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<int>> RunDueAsync(DateTime? asOf = null)
    {
        var today = (asOf ?? DateTime.Today).Date;
        var generated = 0;

        await using var c = await _database.OpenAsync();
        var due = c.CreateCommand();
        due.CommandText = """
            SELECT id FROM recurring_invoices
            WHERE is_active=1 AND date(next_date) <= date($asOf)
            ORDER BY next_date, id;
            """;
        due.Parameters.AddWithValue("$asOf", SqliteRead.IsoDate(today));
        var ids = new List<int>();
        await using (var r = await due.ExecuteReaderAsync())
            while (await r.ReadAsync()) ids.Add(SqliteRead.Int(r, "id"));

        foreach (var id in ids)
        {
            var template = await GetByIdAsync(id);
            if (template is null || !template.IsActive) continue;

            var invoice = new Invoice
            {
                Type = template.Type,
                InvoiceDate = template.NextDate.Date,
                PartyId = template.PartyId,
                Description = template.Description ?? template.Title,
                PaymentType = PaymentType.Credit
            };
            foreach (var line in template.Lines)
            {
                invoice.Lines.Add(new InvoiceLine
                {
                    ProductId = line.ProductId,
                    Description = line.Description,
                    Quantity = line.Quantity,
                    UnitPrice = line.UnitPrice,
                    Discount = line.Discount,
                    TaxRate = line.TaxRate,
                    AccountId = line.AccountId
                });
            }

            var result = await _invoices.CreateAsync(invoice);
            if (result.Success)
            {
                generated++;
                await AdvanceAsync(c, template, result.Value, today, null);
            }
            else
            {
                await AdvanceAsync(c, template, null, today, result.Error ?? "ثبت فاکتور تکرارشونده ناموفق بود.");
            }
        }
        return ServiceResult<int>.Ok(generated);
    }

    private static async Task AdvanceAsync(SqliteConnection c, RecurringInvoice template, int? generatedInvoiceId,
        DateTime asOf, string? error)
    {
        var interval = Math.Max(1, template.IntervalMonths);
        var next = PersianDateUtil.AddMonths(template.NextDate.Date, interval);
        // Skip missed periods instead of flooding the ledger with old invoices.
        var guard = 0;
        while (next.Date <= asOf && guard++ < 240)
            next = PersianDateUtil.AddMonths(next, interval);

        var cmd = c.CreateCommand();
        cmd.CommandText = error is null
            ? """
              UPDATE recurring_invoices
              SET next_date=$next, last_generated_at=$generated, last_error=NULL
              WHERE id=$id;
              """
            : """
              UPDATE recurring_invoices
              SET next_date=$next, last_error=$error, is_active=0
              WHERE id=$id;
              """;
        cmd.Parameters.AddWithValue("$next", SqliteRead.Iso(next.Date));
        cmd.Parameters.AddWithValue("$id", template.Id);
        if (error is null)
            cmd.Parameters.AddWithValue("$generated", SqliteRead.Iso(DateTime.Now));
        else
            cmd.Parameters.AddWithValue("$error", error);
        await cmd.ExecuteNonQueryAsync();
    }

    private static async Task<List<RecurringInvoiceLine>> LoadLinesAsync(SqliteConnection c, int recurringId)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT * FROM recurring_invoice_lines WHERE recurring_id=$id ORDER BY id;
            """;
        cmd.Parameters.AddWithValue("$id", recurringId);
        var lines = new List<RecurringInvoiceLine>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) lines.Add(MapLine(r));
        return lines;
    }

    private static RecurringInvoice MapHeader(SqliteDataReader r) => new()
    {
        Id = SqliteRead.Int(r, "id"),
        Title = SqliteRead.Str(r, "title", ""),
        SourceInvoiceId = SqliteRead.IntNull(r, "source_invoice_id"),
        PartyId = SqliteRead.Int(r, "party_id"),
        PartyName = SqliteRead.Str(r, "party_name", ""),
        Type = (InvoiceType)SqliteRead.Int(r, "invoice_type"),
        Description = SqliteRead.Str(r, "description"),
        IntervalMonths = SqliteRead.Int(r, "interval_months"),
        NextDate = SqliteRead.Date(r, "next_date"),
        IsActive = SqliteRead.Int(r, "is_active") == 1,
        LastGeneratedAt = SqliteRead.DateNull(r, "last_generated_at"),
        LastError = SqliteRead.Str(r, "last_error"),
        CreatedAt = SqliteRead.Date(r, "created_at")
    };

    private static RecurringInvoiceLine MapLine(SqliteDataReader r) => new()
    {
        Id = SqliteRead.Int(r, "id"),
        RecurringId = SqliteRead.Int(r, "recurring_id"),
        ProductId = SqliteRead.IntNull(r, "product_id"),
        Description = SqliteRead.Str(r, "description", ""),
        Quantity = SqliteRead.Dec(r, "quantity"),
        UnitPrice = SqliteRead.Money(r, "unit_price"),
        Discount = SqliteRead.Money(r, "discount"),
        TaxRate = SqliteRead.Dec(r, "tax_rate"),
        AccountId = SqliteRead.Int(r, "account_id")
    };

    private static async Task InsertLineAsync(SqliteConnection c, SqliteTransaction tx, int recurringId,
        int? productId, string description, decimal quantity, decimal unitPrice, decimal discount,
        decimal taxRate, int accountId)
    {
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO recurring_invoice_lines(recurring_id, product_id, description, quantity,
                unit_price, discount, tax_rate, account_id)
            VALUES($recurring, $product, $desc, $qty, $price, $discount, $tax, $account);
            """;
        cmd.Parameters.AddWithValue("$recurring", recurringId);
        cmd.Parameters.AddWithValue("$product", (object?)productId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$desc", description);
        cmd.Parameters.AddWithValue("$qty", (double)quantity);
        cmd.Parameters.AddWithValue("$price", Money.Param(unitPrice));
        cmd.Parameters.AddWithValue("$discount", Money.Param(discount));
        cmd.Parameters.AddWithValue("$tax", (double)taxRate);
        cmd.Parameters.AddWithValue("$account", accountId);
        await cmd.ExecuteNonQueryAsync();
    }
}
