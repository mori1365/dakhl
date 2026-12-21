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
            SELECT ch.id, ch.number, ch.serial, ch.sayad_id, ch.bank_name, ch.account_number, ch.amount, ch.due_date, ch.bank_account_id
            FROM cheques ch WHERE ch.invoice_id=$id AND ch.status<>4 ORDER BY ch.due_date, ch.id;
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
                    SayadId = SqliteRead.Str(chr, "sayad_id"),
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

    public async Task<string> GetNextNumberAsync(InvoiceType type, bool proforma = false)
    {
        await using var c = await _database.OpenAsync();
        var prefix = NumberSequence.YearPrefix(PrefixFor(type, proforma), DateTime.Today);
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT next_value FROM document_sequences WHERE prefix=$p";
        cmd.Parameters.AddWithValue("$p", prefix);
        var raw = await cmd.ExecuteScalarAsync();
        var next = raw is null ? 1 : Convert.ToInt32(raw);
        return $"{prefix}-{next.ToString().PadLeft(4, '0')}";
    }

    private static string PrefixFor(InvoiceType type, bool proforma = false)
    {
        if (proforma) return "PRO";
        return type switch
        {
            InvoiceType.Purchase => "PUR",
            InvoiceType.SaleReturn => "SRT",
            InvoiceType.PurchaseReturn => "PRT",
            _ => "INV"
        };
    }

    public async Task<ServiceResult<int>> CreateAsync(Invoice invoice)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (invoice.PartyId <= 0) return ServiceResult<int>.Fail("انتخاب طرف حساب الزامی است.");
        if (invoice.Lines.Count == 0) return ServiceResult<int>.Fail("فاکتور باید حداقل یک ردیف داشته باشد.");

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
        invoice.DiscountTotal = Math.Round(Math.Max(0, invoice.DiscountTotal), 2);
        if (invoice.DiscountTotal > invoice.Subtotal)
            return ServiceResult<int>.Fail("تخفیف کل نمی‌تواند از جمع اقلام بیشتر باشد.");
        invoice.TaxAmount = Math.Round(invoice.Lines.Sum(x => x.TaxAmount), 2);
        invoice.Total = invoice.Subtotal - invoice.DiscountTotal + invoice.TaxAmount;
        if (invoice.Total <= 0) return ServiceResult<int>.Fail("مبلغ فاکتور باید بزرگ‌تر از صفر باشد.");

        var isProforma = invoice.Status == InvoiceStatus.Proforma;
        if (isProforma && invoice.IsReturn)
            return ServiceResult<int>.Fail("برای برگشت از فروش یا خرید نمی‌توان پیش‌فاکتور صادر کرد.");

        // برگشتی‌ها همیشه به‌صورت نسیه ثبت می‌شوند و تسویه نقدی آن‌ها از خزانه انجام می‌گیرد.
        if (invoice.IsReturn)
        {
            invoice.PaymentType = PaymentType.Credit;
            invoice.DueDate = invoice.InvoiceDate;
        }
        if (isProforma)
        {
            invoice.PaymentType = PaymentType.Credit;
            invoice.DueDate ??= invoice.InvoiceDate.AddDays(30);
        }

        NormalizePaymentRows(invoice);
        var paymentError = isProforma ? null : ValidatePaymentRows(invoice);
        if (paymentError is not null) return ServiceResult<int>.Fail(paymentError);

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        try
        {
            await FiscalLock.EnsureOpenAsync(c, invoice.InvoiceDate, "ثبت فاکتور");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<int>.Fail(ex.Message);
        }

        var party = c.CreateCommand();
        party.Transaction = tx;
        party.CommandText = "SELECT name, is_active, credit_limit FROM parties WHERE id=$id";
        party.Parameters.AddWithValue("$id", invoice.PartyId);
        decimal partyCreditLimit = 0m;
        await using (var pr = await party.ExecuteReaderAsync())
        {
            if (!await pr.ReadAsync()) return ServiceResult<int>.Fail("طرف حساب یافت نشد.");
            if (SqliteRead.Int(pr, "is_active") == 0) return ServiceResult<int>.Fail("طرف حساب غیرفعال است.");
            invoice.PartyName = SqliteRead.Str(pr, "name", "");
            partyCreditLimit = SqliteRead.Money(pr, "credit_limit");
        }

        var creditError = await CheckCreditLimitAsync(c, tx, invoice, partyCreditLimit);
        if (creditError is not null) return ServiceResult<int>.Fail(creditError);

        var number = await NumberSequence.NextAsync(c, tx,
            NumberSequence.YearPrefix(PrefixFor(invoice.Type, isProforma), invoice.InvoiceDate), 4);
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
            VALUES($number, $type, $date, $due, $party, $payment, $cashbox, $bank, $desc, $subtotal, $discount,
                $tax, $total, 0, $status, NULL, $chequeNumber, $chequeSerial, $chequeBank, $chequeAccount,
                $chequeDue, $depositBank, $installmentCount, $firstInstallment, $downPayment, $downCash, $downBank,
                $cashAmount, $chequeAmount, $installmentAmount, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$number", invoice.Number);
        insert.Parameters.AddWithValue("$type", (int)invoice.Type);
        insert.Parameters.AddWithValue("$status", isProforma ? (int)InvoiceStatus.Proforma : (int)InvoiceStatus.Posted);
        insert.Parameters.AddWithValue("$date", SqliteRead.Iso(invoice.InvoiceDate));
        insert.Parameters.AddWithValue("$due", SqliteRead.DbDate(invoice.DueDate));
        insert.Parameters.AddWithValue("$party", invoice.PartyId);
        insert.Parameters.AddWithValue("$payment", (int)invoice.PaymentType);
        insert.Parameters.AddWithValue("$cashbox", (object?)invoice.CashboxId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$bank", (object?)invoice.BankAccountId ?? DBNull.Value);
        insert.Parameters.AddWithValue("$desc", (object?)invoice.Description ?? DBNull.Value);
        insert.Parameters.AddWithValue("$subtotal", Money.Param(invoice.Subtotal));
        insert.Parameters.AddWithValue("$discount", Money.Param(invoice.DiscountTotal));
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

        if (!isProforma)
        {
            var isReturn = invoice.IsReturn;
            await InventoryWriter.ApplyInvoiceAsync(c, tx, invoice);
            var ledgerLines = await BuildInvoiceLedgerAsync(c, tx, invoice);

            var journalId = await LedgerWriter.PostAsync(c, tx, invoice.InvoiceDate,
                $"{(isReturn ? "ثبت برگشتی" : "صدور فاکتور")} {invoice.TypeName} شماره {invoice.Number}",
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
                case PaymentType.Credit:
                {
                    invoice.PaidAmount = 0;
                    invoice.DueDate ??= invoice.InvoiceDate.AddDays(30);
                    break;
                }
            }
        }
        else
        {
            invoice.PaidAmount = 0;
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
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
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

    public async Task<ServiceResult> UpdateAsync(Invoice invoice)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (invoice.Id <= 0) return ServiceResult.Fail("فاکتور یافت نشد.");
        if (invoice.PartyId <= 0) return ServiceResult.Fail("انتخاب طرف حساب الزامی است.");
        if (invoice.Lines.Count == 0) return ServiceResult.Fail("فاکتور باید حداقل یک ردیف داشته باشد.");

        foreach (var line in invoice.Lines)
        {
            if (string.IsNullOrWhiteSpace(line.Description))
                return ServiceResult.Fail("شرح کالا یا خدمت در همه ردیف‌ها الزامی است.");
            if (line.Quantity <= 0) return ServiceResult.Fail("تعداد باید بزرگ‌تر از صفر باشد.");
            if (line.UnitPrice < 0) return ServiceResult.Fail("مبلغ واحد نمی‌تواند منفی باشد.");
            if (line.AccountId <= 0) return ServiceResult.Fail("حساب درآمد/هزینه هر ردیف را انتخاب کنید.");
            line.Description = line.Description.Trim();
        }

        invoice.Subtotal = Math.Round(invoice.Lines.Sum(x => x.NetAmount), 2);
        invoice.DiscountTotal = Math.Round(Math.Max(0, invoice.DiscountTotal), 2);
        if (invoice.DiscountTotal > invoice.Subtotal)
            return ServiceResult.Fail("تخفیف کل نمی‌تواند از جمع اقلام بیشتر باشد.");
        invoice.TaxAmount = Math.Round(invoice.Lines.Sum(x => x.TaxAmount), 2);
        invoice.Total = invoice.Subtotal - invoice.DiscountTotal + invoice.TaxAmount;
        if (invoice.Total <= 0) return ServiceResult.Fail("مبلغ فاکتور باید بزرگ‌تر از صفر باشد.");

        var existing = await GetByIdAsync(invoice.Id);
        if (existing is null) return ServiceResult.Fail("فاکتور یافت نشد.");
        if (existing.Status == InvoiceStatus.Cancelled)
            return ServiceResult.Fail("فاکتور لغو شده قابل ویرایش نیست.");
        if (existing.PaidAmount > 0.009m)
            return ServiceResult.Fail("فاکتور دارای پرداخت است و قابل ویرایش نیست. ابتدا پرداخت‌های مرتبط را حذف کنید.");

        invoice.Number = existing.Number;
        invoice.PaymentType = PaymentType.Credit;
        invoice.PaidAmount = 0;

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        try
        {
            await FiscalLock.EnsureOpenAsync(c, existing.InvoiceDate, "ویرایش فاکتور");
        }
        catch (InvalidOperationException ex)
        {
            await tx.RollbackAsync();
            return ServiceResult.Fail(ex.Message);
        }

        var linked = c.CreateCommand();
        linked.Transaction = tx;
        linked.CommandText = """
            SELECT (SELECT COUNT(*) FROM cheques WHERE invoice_id=$id AND status<>4)
                 + (SELECT COUNT(*) FROM installment_plans WHERE invoice_id=$id AND status<>3)
                 + (SELECT COUNT(*) FROM cash_transactions WHERE invoice_id=$id);
            """;
        linked.Parameters.AddWithValue("$id", invoice.Id);
        if (Convert.ToInt32(await linked.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("برای این فاکتور چک، قسط یا تراکنش ثبت شده است و قابل ویرایش نیست.");

        var party = c.CreateCommand();
        party.Transaction = tx;
        party.CommandText = "SELECT name, is_active, credit_limit FROM parties WHERE id=$id";
        party.Parameters.AddWithValue("$id", invoice.PartyId);
        decimal partyCreditLimit = 0m;
        await using (var pr = await party.ExecuteReaderAsync())
        {
            if (!await pr.ReadAsync()) return ServiceResult.Fail("طرف حساب یافت نشد.");
            if (SqliteRead.Int(pr, "is_active") == 0) return ServiceResult.Fail("طرف حساب غیرفعال است.");
            invoice.PartyName = SqliteRead.Str(pr, "name", "");
            partyCreditLimit = SqliteRead.Money(pr, "credit_limit");
        }

        // برگشت سند قبلی؛ فاکتور پس از ویرایش یک سند جدید و متوازن می‌گیرد.
        if (existing.JournalEntryId is int oldEntryId)
        {
            var oldStatus = c.CreateCommand();
            oldStatus.Transaction = tx;
            oldStatus.CommandText = "SELECT status FROM journal_entries WHERE id=$id";
            oldStatus.Parameters.AddWithValue("$id", oldEntryId);
            var statusValue = await oldStatus.ExecuteScalarAsync();
            if (statusValue is not null and not DBNull && Convert.ToInt32(statusValue) == 1)
            {
                var linesCmd = c.CreateCommand();
                linesCmd.Transaction = tx;
                linesCmd.CommandText = "SELECT account_id, party_id, debit, credit, description FROM journal_lines WHERE entry_id=$id";
                linesCmd.Parameters.AddWithValue("$id", oldEntryId);
                var reversed = new List<LedgerLineData>();
                await using (var r = await linesCmd.ExecuteReaderAsync())
                {
                    while (await r.ReadAsync())
                        reversed.Add(new LedgerLineData(SqliteRead.Int(r, "account_id"),
                            SqliteRead.Money(r, "credit"), SqliteRead.Money(r, "debit"),
                            SqliteRead.IntNull(r, "party_id"), "برگشت ویرایش فاکتور " + existing.Number));
                }
                if (reversed.Count > 0)
                {
                    var reversalNumber = await NumberSequence.NextAsync(c, tx,
                        NumberSequence.YearPrefix("JV", DateTime.Today), 5);
                    await LedgerWriter.PostAsync(c, tx, DateTime.Today,
                        "برگشت ویرایش فاکتور " + existing.Number, JournalSource.Invoice, invoice.Id,
                        reversed, reversalNumber);
                }
                var mark = c.CreateCommand();
                mark.Transaction = tx;
                mark.CommandText = "UPDATE journal_entries SET status=2 WHERE id=$id";
                mark.Parameters.AddWithValue("$id", oldEntryId);
                await mark.ExecuteNonQueryAsync();
            }
        }

        // Restore the stock quantities and moving-average costs recorded by the
        // previous version of the invoice before applying the edited lines.
        await InventoryWriter.ReverseInvoiceAsync(c, tx, existing);

        var creditError = await CheckCreditLimitAsync(c, tx, invoice, partyCreditLimit);
        if (creditError is not null) return ServiceResult.Fail(creditError);

        var update = c.CreateCommand();
        update.Transaction = tx;
        update.CommandText = """
            UPDATE invoices SET invoice_type=$type, invoice_date=$date, due_date=$due, party_id=$party,
                payment_type=$payment, description=$desc, subtotal=$subtotal, discount_total=$discount,
                tax_amount=$tax, total=$total, paid_amount=0, journal_entry_id=NULL,
                cashbox_id=NULL, bank_account_id=NULL, cheque_number=NULL, cheque_serial=NULL,
                cheque_bank_name=NULL, cheque_account_number=NULL, cheque_due_date=NULL,
                deposit_bank_account_id=NULL, installment_count=0, first_installment_date=NULL,
                down_payment=0, down_payment_cashbox_id=NULL, down_payment_bank_account_id=NULL,
                cash_amount=0, cheque_amount=0, installment_amount=0
            WHERE id=$id;
            """;
        update.Parameters.AddWithValue("$type", (int)invoice.Type);
        update.Parameters.AddWithValue("$date", SqliteRead.Iso(invoice.InvoiceDate));
        update.Parameters.AddWithValue("$due", SqliteRead.DbDate(invoice.DueDate));
        update.Parameters.AddWithValue("$party", invoice.PartyId);
        update.Parameters.AddWithValue("$payment", (int)invoice.PaymentType);
        update.Parameters.AddWithValue("$desc", (object?)invoice.Description ?? DBNull.Value);
        update.Parameters.AddWithValue("$subtotal", Money.Param(invoice.Subtotal));
        update.Parameters.AddWithValue("$discount", Money.Param(invoice.DiscountTotal));
        update.Parameters.AddWithValue("$tax", Money.Param(invoice.TaxAmount));
        update.Parameters.AddWithValue("$total", Money.Param(invoice.Total));
        update.Parameters.AddWithValue("$id", invoice.Id);
        await update.ExecuteNonQueryAsync();

        var deleteLines = c.CreateCommand();
        deleteLines.Transaction = tx;
        deleteLines.CommandText = "DELETE FROM invoice_lines WHERE invoice_id=$id";
        deleteLines.Parameters.AddWithValue("$id", invoice.Id);
        await deleteLines.ExecuteNonQueryAsync();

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

        await InventoryWriter.ApplyInvoiceAsync(c, tx, invoice);
        var ledgerLines = await BuildInvoiceLedgerAsync(c, tx, invoice);
        var journalId = await LedgerWriter.PostAsync(c, tx, invoice.InvoiceDate,
            $"ویرایش {invoice.TypeName} شماره {invoice.Number}", JournalSource.Invoice, invoice.Id, ledgerLines);
        invoice.JournalEntryId = journalId;

        var setJournal = c.CreateCommand();
        setJournal.Transaction = tx;
        setJournal.CommandText = "UPDATE invoices SET journal_entry_id=$journal WHERE id=$id";
        setJournal.Parameters.AddWithValue("$journal", journalId);
        setJournal.Parameters.AddWithValue("$id", invoice.Id);
        await setJournal.ExecuteNonQueryAsync();

        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        var invoice = await GetByIdAsync(id);
        if (invoice is null) return ServiceResult.Fail("فاکتور یافت نشد.");

        if (invoice.Status is InvoiceStatus.Posted or InvoiceStatus.Proforma)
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

    public async Task<ServiceResult<int>> ConvertProformaAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        var proforma = await GetByIdAsync(id);
        if (proforma is null) return ServiceResult<int>.Fail("پیش‌فاکتور یافت نشد.");
        if (proforma.Status != InvoiceStatus.Proforma)
            return ServiceResult<int>.Fail("این سند پیش‌فاکتور فعال نیست و قابل تبدیل نیست.");

        var invoice = new Invoice
        {
            Type = proforma.Type,
            InvoiceDate = DateTime.Today,
            DueDate = DateTime.Today.AddDays(30),
            PartyId = proforma.PartyId,
            PaymentType = PaymentType.Credit,
            Description = proforma.Description,
            DiscountTotal = proforma.DiscountTotal
        };
        foreach (var line in proforma.Lines)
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

        var created = await CreateAsync(invoice);
        if (!created.Success) return created;

        await using var c = await _database.OpenAsync();
        var update = c.CreateCommand();
        update.CommandText = "UPDATE invoices SET status=4, converted_invoice_id=$converted WHERE id=$id AND status=3;";
        update.Parameters.AddWithValue("$converted", created.Value);
        update.Parameters.AddWithValue("$id", id);
        await update.ExecuteNonQueryAsync();
        return ServiceResult<int>.Ok(created.Value);
    }

    public async Task<ServiceResult> CancelAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageInvoices)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var invoice = await GetByIdAsync(id);
        if (invoice is null) return ServiceResult.Fail("فاکتور یافت نشد.");
        if (invoice.Status == InvoiceStatus.Cancelled) return ServiceResult.Fail("فاکتور قبلاً لغو شده است.");
        if (invoice.Status == InvoiceStatus.Converted)
            return ServiceResult.Fail("این پیش‌فاکتور قبلاً به فاکتور تبدیل شده است.");
        if (invoice.PaidAmount > 0.009m) return ServiceResult.Fail("فاکتور دارای پرداخت است و قابل لغو نیست. ابتدا اسناد مرتبط را برگشت دهید.");

        if (invoice.Status == InvoiceStatus.Proforma)
        {
            var cancelProforma = c.CreateCommand();
            cancelProforma.CommandText = "UPDATE invoices SET status=2 WHERE id=$id;";
            cancelProforma.Parameters.AddWithValue("$id", invoice.Id);
            await cancelProforma.ExecuteNonQueryAsync();
            return ServiceResult.Ok();
        }

        if (invoice.JournalEntryId is null) return ServiceResult.Fail("سند حسابداری فاکتور یافت نشد.");

        try
        {
            await FiscalLock.EnsureOpenAsync(c, invoice.InvoiceDate, "لغو فاکتور");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail(ex.Message);
        }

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
        await InventoryWriter.ReverseInvoiceAsync(c, tx, invoice);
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
        if (payment == PaymentType.Credit)
        {
            invoice.CashPayments.Clear();
            invoice.ChequePayments.Clear();
            invoice.InstallmentPayments.Clear();
            invoice.DownPayment = 0;
            invoice.DownPaymentCashboxId = null;
            invoice.DownPaymentBankAccountId = null;
            invoice.CashAmount = 0;
            invoice.ChequeAmount = 0;
            invoice.InstallmentAmount = 0;
            return;
        }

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

    /// <summary>
    /// Builds the balanced journal lines for an invoice or return. Invoice-level
    /// discount is distributed proportionally over the lines so each revenue or
    /// expense account receives its exact share.
    /// </summary>
    private static async Task<List<LedgerLineData>> BuildInvoiceLedgerAsync(
        SqliteConnection c, SqliteTransaction tx, Invoice invoice)
    {
        var ar = await TreasuryWriter.AccountIdAsync(c, tx, "1103");
        var ap = await TreasuryWriter.AccountIdAsync(c, tx, "2101");
        var taxSale = await TreasuryWriter.AccountIdAsync(c, tx, "2102");
        var taxPurchase = await TreasuryWriter.AccountIdAsync(c, tx, "1106");
        var inventory = await TreasuryWriter.AccountIdAsync(c, tx, "1104");
        var cogs = await TreasuryWriter.AccountIdAsync(c, tx, "5101");
        var ledgerLines = new List<LedgerLineData>();
        var isReturn = invoice.IsReturn;
        var docLabel = isReturn ? "برگشت" : "فاکتور";
        var lineAmounts = InvoiceMath.AllocateNetAmounts(invoice);
        var trackedProducts = await InventoryWriter.LoadTrackedProductsAsync(c, tx, invoice.Lines);

        if (invoice.Type is InvoiceType.Sale or InvoiceType.SaleReturn)
        {
            ledgerLines.Add(new LedgerLineData(ar,
                isReturn ? 0m : invoice.Total, isReturn ? invoice.Total : 0m, invoice.PartyId,
                $"{(isReturn ? "بستانکار از" : "طلب از")} {invoice.PartyName} — {docLabel} {invoice.Number}",
                InvoiceId: invoice.Id));
            for (var i = 0; i < invoice.Lines.Count; i++)
            {
                var line = invoice.Lines[i];
                var amount = lineAmounts[i];
                ledgerLines.Add(new LedgerLineData(line.AccountId,
                    isReturn ? amount : 0m, isReturn ? 0m : amount, null,
                    $"{line.Description} — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
            }
            if (invoice.TaxAmount > 0)
                ledgerLines.Add(new LedgerLineData(taxSale,
                    isReturn ? invoice.TaxAmount : 0m, isReturn ? 0m : invoice.TaxAmount, null,
                    $"مالیات فروش — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));

            // Cost of goods sold is recognised together with the sale so that
            // the inventory asset and the expense stay in the same journal.
            var movementType = isReturn ? InventoryMovementType.In : InventoryMovementType.Out;
            var cost = await InventoryWriter.MovementCostAsync(c, tx,
                InventoryWriter.SourceType(invoice.Type), invoice.Id, movementType);
            if (cost > 0.009m)
            {
                if (isReturn)
                {
                    ledgerLines.Add(new LedgerLineData(inventory, cost, 0m, null,
                        $"برگشت بهای تمام شده — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
                    ledgerLines.Add(new LedgerLineData(cogs, 0m, cost, null,
                        $"برگشت بهای تمام شده — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
                }
                else
                {
                    ledgerLines.Add(new LedgerLineData(cogs, cost, 0m, null,
                        $"بهای تمام شده کالای فروش رفته — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
                    ledgerLines.Add(new LedgerLineData(inventory, 0m, cost, null,
                        $"خروج کالا از انبار — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
                }
            }
        }
        else
        {
            for (var i = 0; i < invoice.Lines.Count; i++)
            {
                var line = invoice.Lines[i];
                var amount = lineAmounts[i];
                // Goods tracked in inventory are capitalised on purchase and
                // released on purchase return; services keep their expense account.
                var accountId = line.ProductId is int productId && trackedProducts.ContainsKey(productId)
                    ? inventory
                    : line.AccountId;
                ledgerLines.Add(new LedgerLineData(accountId,
                    isReturn ? 0m : amount, isReturn ? amount : 0m, null,
                    $"{line.Description} — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
            }
            if (invoice.TaxAmount > 0)
                ledgerLines.Add(new LedgerLineData(taxPurchase,
                    isReturn ? 0m : invoice.TaxAmount, isReturn ? invoice.TaxAmount : 0m, null,
                    $"مالیات خرید — {docLabel} {invoice.Number}", InvoiceId: invoice.Id));
            ledgerLines.Add(new LedgerLineData(ap,
                isReturn ? invoice.Total : 0m, isReturn ? 0m : invoice.Total, invoice.PartyId,
                $"{(isReturn ? "طلب از" : "بدهی به")} {invoice.PartyName} — {docLabel} {invoice.Number}",
                InvoiceId: invoice.Id));
        }

        return ledgerLines;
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

        if (invoice.PaymentType == PaymentType.Credit)
        {
            if (cash.Count + cheques.Count + installments.Count > 0)
                return "برای فاکتور نسیه نباید ردیف پرداخت ثبت شود.";
            return null;
        }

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

    /// <summary>
    /// Blocks a credit sale that would push the party's open receivable above
    /// the configured credit limit. A limit of zero means unlimited.
    /// </summary>
    private static async Task<string?> CheckCreditLimitAsync(SqliteConnection c, SqliteTransaction tx,
        Invoice invoice, decimal creditLimit)
    {
        if (creditLimit <= 0 || invoice.Type != InvoiceType.Sale || invoice.Status == InvoiceStatus.Proforma) return null;

        var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT COALESCE(SUM(l.debit - l.credit), 0)
            FROM journal_lines l
            JOIN journal_entries e ON e.id = l.entry_id AND e.status IN (1,2)
            JOIN accounts a ON a.id = l.account_id
            WHERE l.party_id = $party AND a.type = 1;
            """;
        cmd.Parameters.AddWithValue("$party", invoice.PartyId);
        var currentReceivable = Money.FromScalar(await cmd.ExecuteScalarAsync());

        var immediate = invoice.PaymentType switch
        {
            PaymentType.Cash => invoice.Total,
            PaymentType.Installment => invoice.DownPayment,
            PaymentType.Combined => invoice.CashAmount,
            _ => 0m
        };
        var newExposure = Math.Max(0m, invoice.Total - immediate);
        if (currentReceivable + newExposure <= creditLimit + 0.009m) return null;

        return $"سقف اعتبار مشتری {FaText.Number(creditLimit)} ریال است؛ مانده مطالبات فعلی {FaText.Number(Math.Max(0, currentReceivable))} ریال " +
               $"و مبلغ اعتباری این فاکتور {FaText.Number(newExposure)} ریال است. " +
               "برای ادامه، سقف اعتبار مشتری را در پرونده او افزایش دهید یا بخشی از مبلغ را نقدی/چکی دریافت کنید.";
    }

    private static async Task<string?> PostCashMovementAsync(SqliteConnection c, SqliteTransaction tx,
        Invoice invoice, decimal amount, int? cashboxId, int? bankAccountId, string description,
        JournalSource source, int sourceId)
    {
        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, cashboxId, bankAccountId);
        if (account is null) return "صندوق یا حساب بانکی انتخاب‌شده معتبر نیست.";
        if (invoice.Type is InvoiceType.Sale or InvoiceType.PurchaseReturn)
            await TreasuryWriter.ReceiveAsync(c, tx, invoice.InvoiceDate, invoice.PartyId, amount,
                account, invoice.Id, null, null, description, source, sourceId,
                counterAccountCode: invoice.Type == InvoiceType.PurchaseReturn ? "2101" : "1103");
        else
            await TreasuryWriter.PayAsync(c, tx, invoice.InvoiceDate, invoice.PartyId, amount,
                account, invoice.Id, null, null, description, source, sourceId,
                counterAccountCode: invoice.Type == InvoiceType.SaleReturn ? "1103" : "2101");
        return null;
    }

    private static async Task InsertChequeAsync(SqliteConnection c, SqliteTransaction tx,
        Invoice invoice, InvoiceChequePayment row, string description)
    {
        var cheque = c.CreateCommand();
        cheque.Transaction = tx;
        cheque.CommandText = """
            INSERT INTO cheques(number, serial, sayad_id, direction, status, party_id, bank_name, account_number,
                amount, issue_date, due_date, invoice_id, installment_id, bank_account_id, description,
                journal_entry_id, settlement_journal_id, created_at, settled_at)
            VALUES($number, $serial, $sayad, $direction, 1, $party, $bank, $account, $amount, $issue, $due,
                $invoice, NULL, $deposit, $desc, NULL, NULL, $created, NULL);
            """;
        cheque.Parameters.AddWithValue("$number", row.Number);
        cheque.Parameters.AddWithValue("$serial", (object?)row.Serial ?? DBNull.Value);
        cheque.Parameters.AddWithValue("$sayad", string.IsNullOrWhiteSpace(row.SayadId) ? DBNull.Value : row.SayadId.Trim());
        cheque.Parameters.AddWithValue("$direction", invoice.Type is InvoiceType.Sale or InvoiceType.PurchaseReturn ? 1 : 2);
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
        var direction = invoice.Type is InvoiceType.Sale or InvoiceType.PurchaseReturn
            ? ChequeDirection.Received : ChequeDirection.Issued;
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
