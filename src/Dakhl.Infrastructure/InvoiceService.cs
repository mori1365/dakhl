using Dakhl.Application;
using Microsoft.Data.Sqlite;

namespace Dakhl.Infrastructure;

public sealed class InvoiceService : IInvoiceService
{
    private readonly SqliteDatabase _database;

    public InvoiceService(SqliteDatabase database) => _database = database;

    public async Task<List<Invoice>> GetAllAsync(InvoiceType? type = null, string? search = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.*, p.name AS party_name
            FROM invoices i JOIN parties p ON p.id = i.party_id
            WHERE ($type IS NULL OR i.invoice_type = $type)
              AND ($search = '' OR i.number LIKE '%' || $search || '%' OR p.name LIKE '%' || $search || '%'
                   OR i.description LIKE '%' || $search || '%')
            ORDER BY i.invoice_date DESC, i.id DESC;
            """;
        cmd.Parameters.AddWithValue("$type", type is null ? DBNull.Value : (int)type.Value);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<Invoice>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Invoice(r));
        return list;
    }

    public async Task<Invoice?> GetByIdAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.*, p.name AS party_name FROM invoices i JOIN parties p ON p.id=i.party_id WHERE i.id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        Invoice? invoice = null;
        await using (var r = await cmd.ExecuteReaderAsync())
        {
            if (await r.ReadAsync()) invoice = Mappers.Invoice(r);
        }
        if (invoice is null) return null;

        var line = c.CreateCommand();
        line.CommandText = """
            SELECT il.*, a.name AS account_name, p.name AS product_name FROM invoice_lines il
            JOIN accounts a ON a.id=il.account_id
            LEFT JOIN products p ON p.id=il.product_id
            WHERE il.invoice_id=$id ORDER BY il.id;
            """;
        line.Parameters.AddWithValue("$id", id);
        await using (var lr = await line.ExecuteReaderAsync())
        {
            while (await lr.ReadAsync()) invoice.Lines.Add(Mappers.InvoiceLine(lr));
        }

        var cash = c.CreateCommand();
        cash.CommandText = """
            SELECT id, amount, cashbox_id, bank_account_id, description
            FROM invoice_cash_payments WHERE invoice_id=$id ORDER BY id;
            """;
        cash.Parameters.AddWithValue("$id", id);
        await using (var cr = await cash.ExecuteReaderAsync())
        {
            while (await cr.ReadAsync())
            {
                invoice.CashPayments.Add(new InvoiceCashPayment
                {
                    Id = SqliteRead.Int(cr, "id"),
                    InvoiceId = id,
                    Amount = SqliteRead.Money(cr, "amount"),
                    CashboxId = SqliteRead.IntNull(cr, "cashbox_id"),
                    BankAccountId = SqliteRead.IntNull(cr, "bank_account_id"),
                    Description = SqliteRead.Str(cr, "description")
                });
            }
        }

        if (invoice.CashPayments.Count == 0 &&
            (invoice.CashboxId is not null || invoice.BankAccountId is not null) &&
            (invoice.PaymentType == PaymentType.Cash || invoice.CashAmount > 0))
        {
            invoice.CashPayments.Add(new InvoiceCashPayment
            {
                InvoiceId = id,
                Amount = invoice.PaymentType == PaymentType.Cash ? invoice.Total : invoice.CashAmount,
                CashboxId = invoice.CashboxId,
                BankAccountId = invoice.BankAccountId
            });
        }

        var cheques = c.CreateCommand();
        cheques.CommandText = """
            SELECT id, number, serial, bank_name, account_number, amount, due_date, bank_account_id
            FROM cheques WHERE invoice_id=$id AND status<>4 ORDER BY due_date, id;
            """;
        cheques.Parameters.AddWithValue("$id", id);
        await using (var chr = await cheques.ExecuteReaderAsync())
        {
            while (await chr.ReadAsync())
            {
                invoice.ChequePayments.Add(new InvoiceChequePayment
                {
                    Id = SqliteRead.Int(chr, "id"),
                    Number = SqliteRead.Str(chr, "number", ""),
                    Serial = SqliteRead.Str(chr, "serial"),
                    BankName = SqliteRead.Str(chr, "bank_name", ""),
                    AccountNumber = SqliteRead.Str(chr, "account_number"),
                    Amount = SqliteRead.Money(chr, "amount"),
                    DueDate = SqliteRead.DateNull(chr, "due_date"),
                    DepositBankAccountId = SqliteRead.IntNull(chr, "bank_account_id")
                });
            }
        }

        if (invoice.ChequePayments.Count == 0 &&
            !string.IsNullOrWhiteSpace(invoice.ChequeNumber) &&
            !string.IsNullOrWhiteSpace(invoice.ChequeBankName) &&
            (invoice.PaymentType == PaymentType.Cheque || invoice.ChequeAmount > 0))
        {
            invoice.ChequePayments.Add(new InvoiceChequePayment
            {
                Number = invoice.ChequeNumber!,
                Serial = invoice.ChequeSerial,
                BankName = invoice.ChequeBankName!,
                AccountNumber = invoice.ChequeAccountNumber,
                Amount = invoice.PaymentType == PaymentType.Cheque ? invoice.Total : invoice.ChequeAmount,
                DueDate = invoice.ChequeDueDate ?? invoice.InvoiceDate,
                DepositBankAccountId = invoice.DepositBankAccountId
            });
        }

        var installments = c.CreateCommand();
        installments.CommandText = """
            SELECT i.id, i.amount, i.due_date
            FROM installments i JOIN installment_plans p ON p.id=i.plan_id
            WHERE p.invoice_id=$id AND p.status<>3 AND i.status<>6
            ORDER BY i.sequence, i.id;
            """;
        installments.Parameters.AddWithValue("$id", id);
        await using (var ir = await installments.ExecuteReaderAsync())
        {
            while (await ir.ReadAsync())
            {
                invoice.InstallmentPayments.Add(new InvoiceInstallmentPayment
                {
                    Id = SqliteRead.Int(ir, "id"),
                    Amount = SqliteRead.Money(ir, "amount"),
                    DueDate = SqliteRead.DateNull(ir, "due_date")
                });
            }
        }
        return invoice;
    }

    public async Task<string> GetNextNumberAsync(InvoiceType type)
    {
        await using var c = await _database.OpenAsync();
        var prefix = NumberSequence.YearPrefix("INV", DateTime.Today);
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT next_value FROM document_sequences WHERE prefix=$p";
        cmd.Parameters.AddWithValue("$p", prefix);
        var raw = await cmd.ExecuteScalarAsync();
        var next = raw is null ? 1 : Convert.ToInt32(raw);
        return $"{prefix}-{next.ToString().PadLeft(4, '0')}";
    }

    public async Task<ServiceResult<int>> CreateAsync(Invoice invoice)
    {
        if (invoice.PartyId <= 0) return ServiceResult<int>.Fail("انتخاب طرف حساب الزامی است.");
        if (invoice.Lines.Count == 0) return ServiceResult<int>.Fail("فاکتور باید حداقل یک ردیف داشته باشد.");
        if (invoice.Type is not (InvoiceType.Sale or InvoiceType.Purchase))
            return ServiceResult<int>.Fail("در حال حاضر صدور فاکتور فروش و خرید پشتیبانی می‌شود.");

        foreach (var line in invoice.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Description))
                return ServiceResult<int>.Fail("شرح کالا یا خدمت در همه ردیف‌ها الزامی است.");
            if (line.Quantity <= 0) return ServiceResult<int>.Fail("تعداد باید بزرگ‌تر از صفر باشد.");
            if (line.UnitPrice < 0) return ServiceResult<int>.Fail("مبلغ واحد نمی‌تواند منفی باشد.");
            if (line.AccountId <= 0) return ServiceResult<int>.Fail("حساب درآمد/هزینه هر ردیف را انتخاب کنید.");
            line.Description = line.Description.Trim();
        }

        invoice.Subtotal = Math.Round(invoice.Lines.Sum(x => x.NetAmount), 2);
        invoice.TaxAmount = Math.Round(invoice.Lines.Sum(x => x.TaxAmount), 2);
        invoice.Total = invoice.Subtotal + invoice.TaxAmount;
        if (invoice.Total <= 0) return ServiceResult<int>.Fail("مبلغ فاکتور باید بزرگ‌تر از صفر باشد.");

        NormalizePaymentRows(invoice);
        var paymentError = ValidatePaymentRows(invoice);
        if (paymentError is not null) return ServiceResult<int>.Fail(paymentError);

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        var party = c.CreateCommand();
        party.Transaction = tx;
        party.CommandText = "SELECT name, is_active FROM parties WHERE id=$id";
        party.Parameters.AddWithValue("$id", invoice.PartyId);
        await using (var pr = await party.ExecuteReaderAsync())
        {
            if (!await pr.ReadAsync()) return ServiceResult<int>.Fail("طرف حساب یافت نشد.");
            if (SqliteRead.Int(pr, "is_active") == 0) return ServiceResult<int>.Fail("طرف حساب غیرفعال است.");
            invoice.PartyName = SqliteRead.Str(pr, "name", "");
        }

        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("INV", invoice.InvoiceDate), 4);
        invoice.Number = number;

        var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO invoices(number, invoice_type, invoice_date, due_date, party_id, payment_type,
                cashbox_id, bank_account_id, description, subtotal, discount_total, tax_amount, total,
                paid_amount, status, journal_entry_id, cheque_number, cheque_serial, cheque_bank_name,
                cheque_account_number, cheque_due_date, deposit_bank_account_id, installment_count,
                first_installment_date, down_payment, down_payment_cashbox_id, down_payment_bank_account_id,
                cash_amount, cheque_amount, installment_amount, created_at)
            VALUES($number, $type, $date, $due, $party, $payment, $cashbox, $bank, $desc, $subtotal, 0,
                $tax, $total, 0, 1, NULL, $chequeNumber, $chequeSerial, $chequeBank, $chequeAccount,
                $chequeDue, $depositBank, $installmentCount, $firstInstallment, $downPayment, $downCash, $downBank,
                $cashAmount, $chequeAmount, $installmentAmount, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$number", invoice.Number);
        insert.Parameters.AddWithValue("$type", (int)invoice.Type);
        insert.Parameters.AddWithValue("$date", SqliteRead.Iso(invoice.InvoiceDate));
        insert.Parameters.AddWithValue("$due", SqliteRead.DbDate(invoice.DueDate));
        insert.Parameters.AddWithValue("$party", invoice.PartyId);
        insert.Parameters.AddWithValue("$payment", (int)invoice.PaymentType);
        insert.Parameters.AddWithValue("$cashbox", (object?)invoice.CashboxId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$bank", (object?)invoice.BankAccountId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$desc", (object?)invoice.Description ?? DBNull.Value);
        insert.Parameters.AddWithValue("$subtotal", Money.Param(invoice.Subtotal));
        insert.Parameters.AddWithValue("$tax", Money.Param(invoice.TaxAmount));
        insert.Parameters.AddWithValue("$total", Money.Param(invoice.Total));
        insert.Parameters.AddWithValue("$chequeNumber", (object?)invoice.ChequeNumber ?? DBNull.Value);
        insert.Parameters.AddWithValue("$chequeSerial", (object?)invoice.ChequeSerial ?? DBNull.Value);
        insert.Parameters.AddWithValue("$chequeBank", (object?)invoice.ChequeBankName ?? DBNull.Value);
        insert.Parameters.AddWithValue("$chequeAccount", (object?)invoice.ChequeAccountNumber ?? DBNull.Value);
        insert.Parameters.AddWithValue("$chequeDue", SqliteRead.DbDate(invoice.ChequeDueDate));
        insert.Parameters.AddWithValue("$depositBank", (object?)invoice.DepositBankAccountId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$installmentCount", invoice.InstallmentCount);
        insert.Parameters.AddWithValue("$firstInstallment", SqliteRead.DbDate(invoice.FirstInstallmentDate));
        insert.Parameters.AddWithValue("$downPayment", Money.Param(invoice.DownPayment));
        insert.Parameters.AddWithValue("$downCash", (object?)invoice.DownPaymentCashboxId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$downBank", (object?)invoice.DownPaymentBankAccountId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$cashAmount", Money.Param(invoice.CashAmount));
        insert.Parameters.AddWithValue("$chequeAmount", Money.Param(invoice.ChequeAmount));
        insert.Parameters.AddWithValue("$installmentAmount", Money.Param(invoice.InstallmentAmount));
        insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        invoice.Id = Convert.ToInt32(await insert.ExecuteScalarAsync());

        var lineCmd = c.CreateCommand();
        lineCmd.Transaction = tx;
        lineCmd.CommandText = """
            INSERT INTO invoice_lines(invoice_id, product_id, description, quantity, unit_price, discount,
                tax_rate, account_id) VALUES($invoice, $product, $desc, $qty, $price, $discount, $tax, $account);
            """;
        foreach (var line in invoice.Lines)
        {
            line.InvoiceId = invoice.Id;
            lineCmd.Parameters.Clear();
            lineCmd.Parameters.AddWithValue("$invoice", invoice.Id);
            lineCmd.Parameters.AddWithValue("$product", (object?)line.ProductId ?? DBNull.Value);
            lineCmd.Parameters.AddWithValue("$desc", line.Description);
            lineCmd.Parameters.AddWithValue("$qty", (double)line.Quantity);
            lineCmd.Parameters.AddWithValue("$price", Money.Param(line.UnitPrice));
            lineCmd.Parameters.AddWithValue("$discount", Money.Param(line.Discount));
            lineCmd.Parameters.AddWithValue("$tax", (double)line.TaxRate);
            lineCmd.Parameters.AddWithValue("$account", line.AccountId);
            await lineCmd.ExecuteNonQueryAsync();
        }

        var ar = await TreasuryWriter.AccountIdAsync(c, tx, "1103");
        var ap = await TreasuryWriter.AccountIdAsync(c, tx, "2101");
        var taxSale = await TreasuryWriter.AccountIdAsync(c, tx, "2102");
        var taxPurchase = await TreasuryWriter.AccountIdAsync(c, tx, "1106");
        var ledgerLines = new List<LedgerLineData>();

        if (invoice.Type == InvoiceType.Sale)
        {
            ledgerLines.Add(new LedgerLineData(ar, invoice.Total, 0m, invoice.PartyId, $"طلب از {invoice.PartyName} — فاکتور {invoice.Number}", InvoiceId: invoice.Id));
            foreach (var line in invoice.Lines)
                ledgerLines.Add(new LedgerLineData(line.AccountId, 0m, line.NetAmount, invoice.PartyId, $"{line.Description} — فاکتور {invoice.Number}", InvoiceId: invoice.Id));
            if (invoice.TaxAmount > 0)
                ledgerLines.Add(new LedgerLineData(taxSale, 0m, invoice.TaxAmount, null, $"مالیات فروش — فاکتور {invoice.Number}", InvoiceId: invoice.Id));
        }
        else
        {
            foreach (var line in invoice.Lines)
                ledgerLines.Add(new LedgerLineData(line.AccountId, line.NetAmount, 0m, invoice.PartyId, $"{line.Description} — فاکتور {invoice.Number}", InvoiceId: invoice.Id));
            if (invoice.TaxAmount > 0)
                ledgerLines.Add(new LedgerLineData(taxPurchase, invoice.TaxAmount, 0m, null, $"مالیات خرید — فاکتور {invoice.Number}", InvoiceId: invoice.Id));
            ledgerLines.Add(new LedgerLineData(ap, 0m, invoice.Total, invoice.PartyId, $"بدهی به {invoice.PartyName} — فاکتور {invoice.Number}", InvoiceId: invoice.Id));
        }

        var journalId = await LedgerWriter.PostAsync(c, tx, invoice.InvoiceDate,
            $"صدور فاکتور {(invoice.Type == InvoiceType.Sale ? "فروش" : "خرید")} شماره {invoice.Number}",
            JournalSource.Invoice, invoice.Id, ledgerLines);
        invoice.JournalEntryId = journalId;

        var updateJournal = c.CreateCommand();
        updateJournal.Transaction = tx;
        updateJournal.CommandText = "UPDATE invoices SET journal_entry_id=$journal WHERE id=$id";
        updateJournal.Parameters.AddWithValue("$journal", journalId);
        updateJournal.Parameters.AddWithValue("$id", invoice.Id);
        await updateJournal.ExecuteNonQueryAsync();

        foreach (var row in invoice.CashPayments)
        {
            var insertCashRow = c.CreateCommand();
            insertCashRow.Transaction = tx;
            insertCashRow.CommandText = """
                INSERT INTO invoice_cash_payments(invoice_id, amount, cashbox_id, bank_account_id,
                    description, created_at)
                VALUES($invoice, $amount, $cashbox, $bank, $desc, $created);
                """;
            insertCashRow.Parameters.AddWithValue("$invoice", invoice.Id);
            insertCashRow.Parameters.AddWithValue("$amount", Money.Param(row.Amount));
            insertCashRow.Parameters.AddWithValue("$cashbox", (object?)row.CashboxId ?? DBNull.Value);
            insertCashRow.Parameters.AddWithValue("$bank", (object?)row.BankAccountId ?? DBNull.Value);
            insertCashRow.Parameters.AddWithValue("$desc", (object?)row.Description ?? DBNull.Value);
            insertCashRow.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            await insertCashRow.ExecuteNonQueryAsync();
        }

        switch (invoice.PaymentType)
        {
            case PaymentType.Cash:
            {
                foreach (var row in invoice.CashPayments)
                {
                    var error = await PostCashMovementAsync(c, tx, invoice, row.Amount, row.CashboxId,
                        row.BankAccountId, $"پرداخت نقدی فاکتور {invoice.Number} — {invoice.PartyName}",
                        JournalSource.Invoice, invoice.Id);
                    if (error is not null) return ServiceResult<int>.Fail(error);
                }
                invoice.PaidAmount = invoice.Total;
                break;
            }
            case PaymentType.Cheque:
            {
                foreach (var row in invoice.ChequePayments)
                    await InsertChequeAsync(c, tx, invoice, row, $"چک فاکتور {invoice.Number}");
                invoice.DueDate = invoice.ChequePayments.Min(x => x.DueDate) ?? invoice.InvoiceDate;
                break;
            }
            case PaymentType.Installment:
            {
                var planId = await CreateInstallmentPlanAsync(c, tx, invoice,
                    invoice.InstallmentPayments, invoice.DownPayment);
                if (invoice.DownPayment > 0)
                {
                    var error = await PostCashMovementAsync(c, tx, invoice, invoice.DownPayment,
                        invoice.DownPaymentCashboxId, invoice.DownPaymentBankAccountId,
                        $"پیش‌پرداخت فاکتور اقساطی {invoice.Number} — {invoice.PartyName}",
                        JournalSource.Installment, planId);
                    if (error is not null) return ServiceResult<int>.Fail("حساب پیش‌پرداخت معتبر نیست.");
                    invoice.PaidAmount = invoice.DownPayment;
                }
                invoice.DueDate = invoice.FirstInstallmentDate;
                break;
            }
            case PaymentType.Combined:
            {
                foreach (var row in invoice.CashPayments)
                {
                    var error = await PostCashMovementAsync(c, tx, invoice, row.Amount,
                        row.CashboxId, row.BankAccountId,
                        $"بخش نقدی فاکتور ترکیبی {invoice.Number} — {invoice.PartyName}",
                        JournalSource.Invoice, invoice.Id);
                    if (error is not null) return ServiceResult<int>.Fail(error);
                }

                foreach (var row in invoice.ChequePayments)
                    await InsertChequeAsync(c, tx, invoice, row, $"چک فاکتور ترکیبی {invoice.Number}");

                if (invoice.InstallmentPayments.Count > 0)
                    await CreateInstallmentPlanAsync(c, tx, invoice, invoice.InstallmentPayments,
                        invoice.CashAmount + invoice.ChequeAmount);

                invoice.PaidAmount = invoice.CashAmount;
                var dueDates = new List<DateTime>();
                if (invoice.ChequePayments.Count > 0)
                    dueDates.AddRange(invoice.ChequePayments.Select(x => x.DueDate ?? invoice.InvoiceDate));
                if (invoice.InstallmentPayments.Count > 0)
                    dueDates.AddRange(invoice.InstallmentPayments.Select(x => x.DueDate ?? invoice.InvoiceDate));
                invoice.DueDate = dueDates.Count > 0 ? dueDates.Min() : invoice.InvoiceDate;
                break;
            }
        }

        var updatePaid = c.CreateCommand();
        updatePaid.Transaction = tx;
        updatePaid.CommandText = "UPDATE invoices SET paid_amount=$paid, due_date=$due WHERE id=$id";
        updatePaid.Parameters.AddWithValue("$paid", Money.Param(invoice.PaidAmount));
        updatePaid.Parameters.AddWithValue("$due", SqliteRead.DbDate(invoice.DueDate));
        updatePaid.Parameters.AddWithValue("$id", invoice.Id);
        await updatePaid.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(invoice.Id);
    }

    public async Task<ServiceResult> UpdateHeaderAsync(int id, DateTime? dueDate, string? description)
    {
        await using var c = await _database.OpenAsync();
        var check = c.CreateCommand();
        check.CommandText = "SELECT status FROM invoices WHERE id=$id";
        check.Parameters.AddWithValue("$id", id);
        var value = await check.ExecuteScalarAsync();
        if (value is null or DBNull) return ServiceResult.Fail("فاکتور یافت نشد.");
        var status = (InvoiceStatus)Convert.ToInt32(value);
        if (status == InvoiceStatus.Cancelled)
            return ServiceResult.Fail("فاکتور لغو شده قابل ویرایش نیست.");

        var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE invoices SET due_date=$due, description=$desc WHERE id=$id";
        cmd.Parameters.AddWithValue("$due", SqliteRead.DbDate(dueDate));
        cmd.Parameters.AddWithValue("$desc", string.IsNullOrWhiteSpace(description) ? DBNull.Value : description.Trim());
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        var invoice = await GetByIdAsync(id);
        if (invoice is null) return ServiceResult.Fail("فاکتور یافت نشد.");

        if (invoice.Status == InvoiceStatus.Posted)
            return await CancelAsync(id);

        if (invoice.Status != InvoiceStatus.Draft)
            return ServiceResult.Fail("این فاکتور قبلاً برگشت خورده و قابل حذف نیست.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        foreach (var table in new[] { "invoice_lines", "invoice_cash_payments" })
        {
            var del = c.CreateCommand();
            del.Transaction = tx;
            del.CommandText = $"DELETE FROM {table} WHERE invoice_id=$id";
            del.Parameters.AddWithValue("$id", id);
            await del.ExecuteNonQueryAsync();
        }
        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "DELETE FROM invoices WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        await cmd.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CancelAsync(int id)
    {
        await using var c = await _database.OpenAsync();
        var invoice = await GetByIdAsync(id);
        if (invoice is null) return ServiceResult.Fail("فاکتور یافت نشد.");
        if (invoice.Status == InvoiceStatus.Cancelled) return ServiceResult.Fail("فاکتور قبلاً لغو شده است.");
        if (invoice.PaidAmount > 0.009m) return ServiceResult.Fail("فاکتور دارای پرداخت است و قابل لغو نیست. ابتدا اسناد مرتبط را برگشت دهید.");
        if (invoice.JournalEntryId is null) return ServiceResult.Fail("سند حسابداری فاکتور یافت نشد.");

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var linesCmd = c.CreateCommand();
        linesCmd.Transaction = tx;
        linesCmd.CommandText = """
            SELECT l.account_id, l.party_id, l.debit, l.credit, l.description
            FROM journal_lines l WHERE l.entry_id=$entry;
            """;
        linesCmd.Parameters.AddWithValue("$entry", invoice.JournalEntryId.Value);
        var reversed = new List<LedgerLineData>();
        await using (var r = await linesCmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
                reversed.Add(new LedgerLineData(SqliteRead.Int(r, "account_id"),
                    SqliteRead.Money(r, "credit"), SqliteRead.Money(r, "debit"),
                    SqliteRead.IntNull(r, "party_id"), "برگشت فاکتور " + invoice.Number));
        }
        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("JV", DateTime.Today), 5);
        await LedgerWriter.PostAsync(c, tx, DateTime.Today, $"برگشت فاکتور {invoice.Number}",
            JournalSource.Invoice, invoice.Id, reversed, number);
        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = "UPDATE invoices SET status=2 WHERE id=$id; UPDATE installment_plans SET status=3 WHERE invoice_id=$id; UPDATE installments SET status=6 WHERE plan_id IN (SELECT id FROM installment_plans WHERE invoice_id=$id); UPDATE cheques SET status=4 WHERE invoice_id=$id AND status=1;";
        update.Parameters.AddWithValue("$id", invoice.Id);
        await update.ExecuteNonQueryAsync();
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    private static void NormalizePaymentRows(Invoice invoice)
    {
        var payment = invoice.PaymentType;
        if (payment != PaymentType.Cash && payment != PaymentType.Combined)
            invoice.CashPayments.Clear();
        if (payment != PaymentType.Cheque && payment != PaymentType.Combined)
            invoice.ChequePayments.Clear();
        if (payment != PaymentType.Installment && payment != PaymentType.Combined)
            invoice.InstallmentPayments.Clear();
        if (payment != PaymentType.Installment)
        {
            invoice.DownPayment = 0;
            invoice.DownPaymentCashboxId = null;
            invoice.DownPaymentBankAccountId = null;
        }

        invoice.CashPayments.RemoveAll(x => x.Amount <= 0);
        invoice.ChequePayments.RemoveAll(x => x.Amount <= 0);
        invoice.InstallmentPayments.RemoveAll(x => x.Amount <= 0);

        // سازگاری با فاکتورهای قدیمی که فقط یک حساب/چک/تعداد قسط در هدر داشتند.
        if (invoice.CashPayments.Count == 0 &&
            (payment == PaymentType.Cash || (payment == PaymentType.Combined && invoice.CashAmount > 0)) &&
            (invoice.CashboxId is not null || invoice.BankAccountId is not null))
        {
            invoice.CashPayments.Add(new InvoiceCashPayment
            {
                Amount = payment == PaymentType.Cash ? invoice.Total : invoice.CashAmount,
                CashboxId = invoice.CashboxId,
                BankAccountId = invoice.BankAccountId
            });
        }

        if (invoice.ChequePayments.Count == 0 && payment is PaymentType.Cheque or PaymentType.Combined &&
            !string.IsNullOrWhiteSpace(invoice.ChequeNumber) &&
            !string.IsNullOrWhiteSpace(invoice.ChequeBankName) &&
            (payment == PaymentType.Cheque || invoice.ChequeAmount > 0))
        {
            invoice.ChequePayments.Add(new InvoiceChequePayment
            {
                Number = invoice.ChequeNumber!,
                Serial = invoice.ChequeSerial,
                BankName = invoice.ChequeBankName!,
                AccountNumber = invoice.ChequeAccountNumber,
                Amount = payment == PaymentType.Cheque ? invoice.Total : invoice.ChequeAmount,
                DueDate = invoice.ChequeDueDate ?? invoice.InvoiceDate,
                DepositBankAccountId = invoice.DepositBankAccountId
            });
        }

        if (invoice.InstallmentPayments.Count == 0 && payment is PaymentType.Installment or PaymentType.Combined &&
            invoice.InstallmentCount > 0)
        {
            var financed = payment == PaymentType.Installment
                ? invoice.Total - invoice.DownPayment
                : invoice.InstallmentAmount;
            var start = invoice.FirstInstallmentDate ?? PersianDateUtil.AddMonths(invoice.InvoiceDate, 1);
            if (financed > 0)
            {
                var per = Math.Round(financed / invoice.InstallmentCount, 2);
                for (var i = 0; i < invoice.InstallmentCount; i++)
                {
                    var amount = i == invoice.InstallmentCount - 1
                        ? financed - per * (invoice.InstallmentCount - 1) : per;
                    invoice.InstallmentPayments.Add(new InvoiceInstallmentPayment
                    {
                        Amount = amount,
                        DueDate = PersianDateUtil.AddMonths(start, i)
                    });
                }
            }
        }

        invoice.CashAmount = Math.Round(invoice.CashPayments.Sum(x => x.Amount), 2);
        invoice.ChequeAmount = Math.Round(invoice.ChequePayments.Sum(x => x.Amount), 2);
        invoice.InstallmentAmount = Math.Round(invoice.InstallmentPayments.Sum(x => x.Amount), 2);

        var firstCash = invoice.CashPayments.FirstOrDefault();
        invoice.CashboxId = firstCash?.CashboxId;
        invoice.BankAccountId = firstCash?.BankAccountId;

        var firstCheque = invoice.ChequePayments.FirstOrDefault();
        invoice.ChequeNumber = firstCheque?.Number;
        invoice.ChequeSerial = firstCheque?.Serial;
        invoice.ChequeBankName = firstCheque?.BankName;
        invoice.ChequeAccountNumber = firstCheque?.AccountNumber;
        invoice.ChequeDueDate = firstCheque?.DueDate;
        invoice.DepositBankAccountId = firstCheque?.DepositBankAccountId;

        invoice.InstallmentCount = invoice.InstallmentPayments.Count;
        invoice.FirstInstallmentDate = invoice.InstallmentPayments.Count > 0
            ? invoice.InstallmentPayments.Min(x => x.DueDate ?? invoice.InvoiceDate)
            : null;

        if (payment == PaymentType.Combined)
            invoice.DownPayment = invoice.CashAmount + invoice.ChequeAmount;
    }

    private static string? ValidatePaymentRows(Invoice invoice)
    {
        var total = invoice.Total;
        var cash = invoice.CashPayments;
        var cheques = invoice.ChequePayments;
        var installments = invoice.InstallmentPayments;

        if (cash.Any(x => x.Amount <= 0))
            return "مبلغ ردیف‌های نقدی باید بزرگ‌تر از صفر باشد.";
        if (cheques.Any(x => x.Amount <= 0))
            return "مبلغ ردیف‌های چک باید بزرگ‌تر از صفر باشد.";
        if (installments.Any(x => x.Amount <= 0))
            return "مبلغ ردیف‌های اقساط باید بزرگ‌تر از صفر باشد.";

        if (invoice.PaymentType == PaymentType.Cash)
        {
            if (cash.Count == 0) return "حداقل یک ردیف پرداخت نقدی وارد کنید.";
            if (cash.Any(x => x.CashboxId is null && x.BankAccountId is null))
                return "حساب دریافت/پرداخت همه ردیف‌های نقدی را انتخاب کنید.";
            if (Math.Abs(cash.Sum(x => x.Amount) - total) > 0.01m)
                return "جمع ردیف‌های نقدی باید برابر مبلغ کل فاکتور باشد.";
            return null;
        }

        if (invoice.PaymentType == PaymentType.Cheque)
        {
            if (cheques.Count == 0) return "حداقل یک ردیف چک وارد کنید.";
            if (cheques.Any(x => string.IsNullOrWhiteSpace(x.Number) || string.IsNullOrWhiteSpace(x.BankName)))
                return "شماره چک و نام بانک همه ردیف‌ها را وارد کنید.";
            if (cheques.Any(x => x.DueDate is null))
                return "تاریخ سررسید همه چک‌ها را وارد کنید.";
            if (Math.Abs(cheques.Sum(x => x.Amount) - total) > 0.01m)
                return "جمع مبالغ چک‌ها باید برابر مبلغ کل فاکتور باشد.";
            return null;
        }

        if (invoice.PaymentType == PaymentType.Installment)
        {
            if (invoice.DownPayment < 0 || invoice.DownPayment >= total)
                return "پیش‌پرداخت باید کمتر از مبلغ کل فاکتور باشد.";
            if (installments.Count == 0) return "حداقل یک ردیف قسط وارد کنید.";
            if (installments.Any(x => x.DueDate is null))
                return "تاریخ سررسید همه اقساط را وارد کنید.";
            if (invoice.DownPayment > 0 && invoice.DownPaymentCashboxId is null && invoice.DownPaymentBankAccountId is null)
                return "برای پیش‌پرداخت، صندوق یا حساب بانکی را انتخاب کنید.";
            if (Math.Abs(invoice.DownPayment + installments.Sum(x => x.Amount) - total) > 0.01m)
                return "جمع پیش‌پرداخت و اقساط باید برابر مبلغ کل فاکتور باشد.";
            return null;
        }

        // Combined
        if (cash.Any(x => x.CashboxId is null && x.BankAccountId is null))
            return "حساب دریافت/پرداخت همه ردیف‌های نقدی را انتخاب کنید.";
        if (cheques.Any(x => string.IsNullOrWhiteSpace(x.Number) || string.IsNullOrWhiteSpace(x.BankName)))
            return "شماره چک و نام بانک همه ردیف‌های چک را وارد کنید.";
        if (cheques.Any(x => x.DueDate is null))
            return "تاریخ سررسید همه چک‌ها را وارد کنید.";
        if (installments.Any(x => x.DueDate is null))
            return "تاریخ سررسید همه اقساط را وارد کنید.";

        var groups = (cash.Count > 0 ? 1 : 0) + (cheques.Count > 0 ? 1 : 0) + (installments.Count > 0 ? 1 : 0);
        if (groups < 2)
            return "در پرداخت ترکیبی حداقل دو روش پرداخت باید مبلغ داشته باشند.";
        if (Math.Abs(cash.Sum(x => x.Amount) + cheques.Sum(x => x.Amount) + installments.Sum(x => x.Amount) - total) > 0.01m)
            return "جمع ردیف‌های نقد، چک و اقساط باید برابر مبلغ کل فاکتور باشد.";
        return null;
    }

    private static async Task<string?> PostCashMovementAsync(SqliteConnection c, SqliteTransaction tx,
        Invoice invoice, decimal amount, int? cashboxId, int? bankAccountId, string description,
        JournalSource source, int sourceId)
    {
        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, cashboxId, bankAccountId);
        if (account is null) return "صندوق یا حساب بانکی انتخاب‌شده معتبر نیست.";
        if (invoice.Type == InvoiceType.Sale)
            await TreasuryWriter.ReceiveAsync(c, tx, invoice.InvoiceDate, invoice.PartyId, amount,
                account, invoice.Id, null, null, description, source, sourceId);
        else
            await TreasuryWriter.PayAsync(c, tx, invoice.InvoiceDate, invoice.PartyId, amount,
                account, invoice.Id, null, null, description, source, sourceId);
        return null;
    }

    private static async Task InsertChequeAsync(SqliteConnection c, SqliteTransaction tx,
        Invoice invoice, InvoiceChequePayment row, string description)
    {
        var cheque = c.CreateCommand();
        cheque.Transaction = tx;
        cheque.CommandText = """
            INSERT INTO cheques(number, serial, direction, status, party_id, bank_name, account_number,
                amount, issue_date, due_date, invoice_id, installment_id, bank_account_id, description,
                journal_entry_id, settlement_journal_id, created_at, settled_at)
            VALUES($number, $serial, $direction, 1, $party, $bank, $account, $amount, $issue, $due,
                $invoice, NULL, $deposit, $desc, NULL, NULL, $created, NULL);
            """;
        cheque.Parameters.AddWithValue("$number", row.Number);
        cheque.Parameters.AddWithValue("$serial", (object?)row.Serial ?? DBNull.Value);
        cheque.Parameters.AddWithValue("$direction", invoice.Type == InvoiceType.Sale ? 1 : 2);
        cheque.Parameters.AddWithValue("$party", invoice.PartyId);
        cheque.Parameters.AddWithValue("$bank", row.BankName);
        cheque.Parameters.AddWithValue("$account", (object?)row.AccountNumber ?? DBNull.Value);
        cheque.Parameters.AddWithValue("$amount", Money.Param(row.Amount));
        cheque.Parameters.AddWithValue("$issue", SqliteRead.Iso(invoice.InvoiceDate));
        cheque.Parameters.AddWithValue("$due", SqliteRead.Iso(row.DueDate ?? invoice.InvoiceDate));
        cheque.Parameters.AddWithValue("$invoice", invoice.Id);
        cheque.Parameters.AddWithValue("$deposit", (object?)row.DepositBankAccountId ?? DBNull.Value);
        cheque.Parameters.AddWithValue("$desc", description);
        cheque.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        await cheque.ExecuteNonQueryAsync();
    }

    private static async Task<int> CreateInstallmentPlanAsync(SqliteConnection c, SqliteTransaction tx,
        Invoice invoice, List<InvoiceInstallmentPayment> rows, decimal downPayment)
    {
        var financed = Math.Round(rows.Sum(x => x.Amount), 2);
        var direction = invoice.Type == InvoiceType.Sale ? ChequeDirection.Received : ChequeDirection.Issued;
        var planNumber = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix("INS", invoice.InvoiceDate), 4);
        var start = rows.Min(x => x.DueDate ?? invoice.InvoiceDate);
        var plan = c.CreateCommand();
        plan.Transaction = tx;
        plan.CommandText = """
            INSERT INTO installment_plans(number, invoice_id, party_id, direction, total_amount,
                down_payment, financed_amount, installment_count, start_date, status, created_at)
            VALUES($number, $invoice, $party, $direction, $total, $down, $financed, $count, $start, 1, $created);
            SELECT last_insert_rowid();
            """;
        plan.Parameters.AddWithValue("$number", planNumber);
        plan.Parameters.AddWithValue("$invoice", invoice.Id);
        plan.Parameters.AddWithValue("$party", invoice.PartyId);
        plan.Parameters.AddWithValue("$direction", (int)direction);
        plan.Parameters.AddWithValue("$total", Money.Param(invoice.Total));
        plan.Parameters.AddWithValue("$down", Money.Param(downPayment));
        plan.Parameters.AddWithValue("$financed", Money.Param(financed));
        plan.Parameters.AddWithValue("$count", rows.Count);
        plan.Parameters.AddWithValue("$start", SqliteRead.Iso(start));
        plan.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        var planId = Convert.ToInt32(await plan.ExecuteScalarAsync());

        var sequence = 0;
        foreach (var row in rows.OrderBy(x => x.DueDate ?? invoice.InvoiceDate))
        {
            sequence++;
            var installment = c.CreateCommand();
            installment.Transaction = tx;
            installment.CommandText = """
                INSERT INTO installments(plan_id, sequence, due_date, amount, paid_amount, status,
                    paid_date, cheque_id, journal_entry_id)
                VALUES($plan, $sequence, $due, $amount, 0, 1, NULL, NULL, NULL);
                """;
            installment.Parameters.AddWithValue("$plan", planId);
            installment.Parameters.AddWithValue("$sequence", sequence);
            installment.Parameters.AddWithValue("$due", SqliteRead.Iso(row.DueDate ?? invoice.InvoiceDate));
            installment.Parameters.AddWithValue("$amount", Money.Param(row.Amount));
            await installment.ExecuteNonQueryAsync();
        }
        return planId;
    }
}
