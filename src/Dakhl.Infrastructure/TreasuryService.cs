using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class TreasuryService : ITreasuryService
{
    private readonly SqliteDatabase _database;

    public TreasuryService(SqliteDatabase database) => _database = database;

    public async Task<List<BankAccount>> GetBanksAsync(bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT b.*, a.name AS gl_account_name,
                   COALESCE((SELECT SUM(l.debit - l.credit) FROM journal_lines l
                             JOIN journal_entries e ON e.id=l.entry_id
                             WHERE l.account_id=b.gl_account_id AND e.status IN (1,2)),0) AS balance
            FROM banks b JOIN accounts a ON a.id=b.gl_account_id
            {(includeInactive ? "" : "WHERE b.is_active=1")}
            ORDER BY b.bank_name, b.name;
            """;
        var list = new List<BankAccount>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Bank(r));
        return list;
    }

    public async Task<List<Cashbox>> GetCashboxesAsync(bool includeInactive = false)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = $"""
            SELECT cb.*, a.name AS gl_account_name,
                   COALESCE((SELECT SUM(l.debit - l.credit) FROM journal_lines l
                             JOIN journal_entries e ON e.id=l.entry_id
                             WHERE l.account_id=cb.gl_account_id AND e.status IN (1,2)),0) AS balance
            FROM cashboxes cb JOIN accounts a ON a.id=cb.gl_account_id
            {(includeInactive ? "" : "WHERE cb.is_active=1")}
            ORDER BY cb.name;
            """;
        var list = new List<Cashbox>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.Cashbox(r));
        return list;
    }

    public async Task<TreasuryBalances> GetBalancesAsync()
    {
        var banks = await GetBanksAsync();
        var cashboxes = await GetCashboxesAsync();
        return new TreasuryBalances
        {
            BankTotal = banks.Sum(x => x.Balance),
            CashTotal = cashboxes.Sum(x => x.Balance)
        };
    }

    public async Task<ServiceResult<int>> SaveBankAsync(BankAccount bank)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(bank.Name)) return ServiceResult<int>.Fail("عنوان حساب الزامی است.");
        if (string.IsNullOrWhiteSpace(bank.BankName)) return ServiceResult<int>.Fail("نام بانک الزامی است.");
        if (bank.OpeningBalance < 0) return ServiceResult<int>.Fail("مانده اولیه نمی‌تواند منفی باشد.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        if (bank.GlAccountId == 0)
        {
            var gl = await CreateChildAccountAsync(c, tx, "1102", bank.Name, AccountType.Asset);
            bank.GlAccountId = gl;
        }

        if (bank.Id == 0)
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO banks(name, bank_name, bank_code, account_number, branch, iban, gl_account_id,
                    opening_balance, is_active, notes, created_at)
                VALUES($name, $bank, $code, $account, $branch, $iban, $gl, $opening, $active, $notes, $created);
                SELECT last_insert_rowid();
                """;
            AddBankParameters(cmd, bank);
            cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            bank.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync());

            if (bank.OpeningBalance > 0)
            {
                var capital = await TreasuryWriter.AccountIdAsync(c, tx, "3101");
                await LedgerWriter.PostAsync(c, tx, DateTime.Today,
                    $"مانده اولیه {bank.BankName} — {bank.Name}", JournalSource.Opening, bank.Id,
                    new[]
                    {
                        new LedgerLineData(bank.GlAccountId, bank.OpeningBalance, 0m, Description: "افتتاح حساب بانکی"),
                        new LedgerLineData(capital, 0m, bank.OpeningBalance, Description: "سرمایه اولیه")
                    });
            }
        }
        else
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE banks SET name=$name, bank_name=$bank, bank_code=$code, account_number=$account, branch=$branch,
                    iban=$iban, opening_balance=$opening, is_active=$active, notes=$notes WHERE id=$id;
                UPDATE accounts SET name=$name WHERE id=$gl;
                """;
            AddBankParameters(cmd, bank);
            cmd.Parameters.AddWithValue("$id", bank.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(bank.Id);
    }

    public async Task<ServiceResult<int>> SaveCashboxAsync(Cashbox cashbox)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (string.IsNullOrWhiteSpace(cashbox.Name)) return ServiceResult<int>.Fail("نام صندوق الزامی است.");
        if (cashbox.OpeningBalance < 0) return ServiceResult<int>.Fail("مانده اولیه نمی‌تواند منفی باشد.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();

        if (cashbox.GlAccountId == 0)
            cashbox.GlAccountId = await CreateChildAccountAsync(c, tx, "1101", cashbox.Name, AccountType.Asset);

        if (cashbox.Id == 0)
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO cashboxes(name, responsible, gl_account_id, opening_balance, is_active, notes, created_at)
                VALUES($name, $responsible, $gl, $opening, $active, $notes, $created);
                SELECT last_insert_rowid();
                """;
            AddCashboxParameters(cmd, cashbox);
            cmd.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
            cashbox.Id = Convert.ToInt32(await cmd.ExecuteScalarAsync());

            if (cashbox.OpeningBalance > 0)
            {
                var capital = await TreasuryWriter.AccountIdAsync(c, tx, "3101");
                await LedgerWriter.PostAsync(c, tx, DateTime.Today,
                    $"مانده اولیه {cashbox.Name}", JournalSource.Opening, cashbox.Id,
                    new[]
                    {
                        new LedgerLineData(cashbox.GlAccountId, cashbox.OpeningBalance, 0m, Description: "افتتاح صندوق"),
                        new LedgerLineData(capital, 0m, cashbox.OpeningBalance, Description: "سرمایه اولیه")
                    });
            }
        }
        else
        {
            var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                UPDATE cashboxes SET name=$name, responsible=$responsible, opening_balance=$opening,
                    is_active=$active, notes=$notes WHERE id=$id;
                UPDATE accounts SET name=$name WHERE id=$gl;
                """;
            AddCashboxParameters(cmd, cashbox);
            cmd.Parameters.AddWithValue("$id", cashbox.Id);
            await cmd.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(cashbox.Id);
    }

    private static void AddBankParameters(SqliteCommand cmd, BankAccount bank)
    {
        cmd.Parameters.AddWithValue("$name", bank.Name.Trim());
        cmd.Parameters.AddWithValue("$bank", bank.BankName.Trim());
        cmd.Parameters.AddWithValue("$code", string.IsNullOrWhiteSpace(bank.BankCode) ? DBNull.Value : bank.BankCode.Trim());
        cmd.Parameters.AddWithValue("$account", (object?)bank.AccountNumber ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$branch", (object?)bank.Branch ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$iban", (object?)bank.Iban ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$gl", bank.GlAccountId);
        cmd.Parameters.AddWithValue("$opening", Money.Param(bank.OpeningBalance));
        cmd.Parameters.AddWithValue("$active", bank.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$notes", (object?)bank.Notes ?? DBNull.Value);
    }

    private static void AddCashboxParameters(SqliteCommand cmd, Cashbox cashbox)
    {
        cmd.Parameters.AddWithValue("$name", cashbox.Name.Trim());
        cmd.Parameters.AddWithValue("$responsible", (object?)cashbox.Responsible ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$gl", cashbox.GlAccountId);
        cmd.Parameters.AddWithValue("$opening", Money.Param(cashbox.OpeningBalance));
        cmd.Parameters.AddWithValue("$active", cashbox.IsActive ? 1 : 0);
        cmd.Parameters.AddWithValue("$notes", (object?)cashbox.Notes ?? DBNull.Value);
    }

    private static async Task<int> CreateChildAccountAsync(SqliteConnection c, SqliteTransaction tx,
        string parentCode, string name, AccountType type)
    {
        var parent = c.CreateCommand();
        parent.Transaction = tx;
        parent.CommandText = "SELECT id, level FROM accounts WHERE code=$code";
        parent.Parameters.AddWithValue("$code", parentCode);
        int parentId;
        int level;
        await using (var r = await parent.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) throw new InvalidOperationException("حساب والد یافت نشد.");
            parentId = SqliteRead.Int(r, "id");
            level = SqliteRead.Int(r, "level");
        }

        var max = c.CreateCommand();
        max.Transaction = tx;
        max.CommandText = "SELECT COALESCE(MAX(CAST(code AS INTEGER)), CAST($parent AS INTEGER)*100) FROM accounts WHERE parent_id=$id";
        max.Parameters.AddWithValue("$id", parentId);
        max.Parameters.AddWithValue("$parent", parentCode);
        var next = Convert.ToInt32(await max.ExecuteScalarAsync()) + 1;
        if (next <= Convert.ToInt32(parentCode) * 100) next = Convert.ToInt32(parentCode) * 100 + 1;

        var insert = c.CreateCommand();
        insert.Transaction = tx;
        insert.CommandText = """
            INSERT INTO accounts(code, name, type, parent_id, level, is_postable, is_active, description, created_at)
            VALUES($code, $name, $type, $parent, $level, 1, 1, NULL, $created);
            SELECT last_insert_rowid();
            """;
        insert.Parameters.AddWithValue("$code", next.ToString());
        insert.Parameters.AddWithValue("$name", name.Trim());
        insert.Parameters.AddWithValue("$type", (int)type);
        insert.Parameters.AddWithValue("$parent", parentId);
        insert.Parameters.AddWithValue("$level", level + 1);
        insert.Parameters.AddWithValue("$created", SqliteRead.Iso(DateTime.Now));
        return Convert.ToInt32(await insert.ExecuteScalarAsync());
    }

    public async Task<List<CashTransaction>> GetTransactionsAsync(DateTime? fromDate = null, DateTime? toDate = null,
        CashTransactionType? type = null, string? search = null)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT t.*, p.name AS party_name, i.number AS invoice_number, cb.name AS cashbox_name,
                   CASE WHEN b.id IS NULL THEN '' ELSE b.bank_name || ' — ' || b.name END AS bank_display,
                   ch.number AS cheque_number
            FROM cash_transactions t
            LEFT JOIN parties p ON p.id=t.party_id
            LEFT JOIN invoices i ON i.id=t.invoice_id
            LEFT JOIN cashboxes cb ON cb.id=t.cashbox_id
            LEFT JOIN banks b ON b.id=t.bank_id
            LEFT JOIN cheques ch ON ch.id=t.cheque_id
            WHERE ($from IS NULL OR date(t.tx_date) >= date($from))
              AND ($to IS NULL OR date(t.tx_date) <= date($to))
              AND ($type IS NULL OR t.type=$type)
              AND ($search = '' OR t.number LIKE '%' || $search || '%' OR t.description LIKE '%' || $search || '%'
                   OR p.name LIKE '%' || $search || '%' OR i.number LIKE '%' || $search || '%'
                   OR ch.number LIKE '%' || $search || '%')
            ORDER BY t.tx_date DESC, t.id DESC;
            """;
        cmd.Parameters.AddWithValue("$from", fromDate is null ? DBNull.Value : SqliteRead.IsoDate(fromDate.Value));
        cmd.Parameters.AddWithValue("$to", toDate is null ? DBNull.Value : SqliteRead.IsoDate(toDate.Value));
        cmd.Parameters.AddWithValue("$type", type is null ? DBNull.Value : (int)type.Value);
        cmd.Parameters.AddWithValue("$search", search?.Trim() ?? "");
        var list = new List<CashTransaction>();
        await using var r = await cmd.ExecuteReaderAsync();
        while (await r.ReadAsync()) list.Add(Mappers.CashTransaction(r));
        return list;
    }

    public async Task<ServiceResult<int>> CreateManualAsync(CashTransaction transaction)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (transaction.Type is not (CashTransactionType.Receipt or CashTransactionType.Payment))
            return ServiceResult<int>.Fail("نوع تراکنش دستی باید دریافت یا پرداخت باشد.");
        if (transaction.Amount <= 0) return ServiceResult<int>.Fail("مبلغ باید بزرگ‌تر از صفر باشد.");
        if (transaction.PartyId is null or 0) return ServiceResult<int>.Fail("طرف حساب را انتخاب کنید.");
        if (transaction.CashboxId is null && transaction.BankAccountId is null)
            return ServiceResult<int>.Fail("صندوق یا حساب بانکی را انتخاب کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        try
        {
            await FiscalLock.EnsureOpenAsync(c, transaction.TransactionDate, "ثبت تراکنش");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<int>.Fail(ex.Message);
        }
        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, transaction.CashboxId, transaction.BankAccountId);
        if (account is null) return ServiceResult<int>.Fail("حساب صندوق/بانک معتبر نیست.");

        int? invoiceId = transaction.InvoiceId is > 0 ? transaction.InvoiceId : null;
        string? invoiceNumber = null;
        InvoiceType? invoiceType = null;
        if (invoiceId is int iid)
        {
            var q = c.CreateCommand();
            q.Transaction = tx;
            q.CommandText = "SELECT number, party_id, invoice_type, status, total, paid_amount FROM invoices WHERE id=$id";
            q.Parameters.AddWithValue("$id", iid);
            string? number = null;
            int partyId = 0;
            InvoiceType type = InvoiceType.Sale;
            InvoiceStatus status = InvoiceStatus.Posted;
            decimal total = 0m, paid = 0m;
            var found = false;
            await using (var r = await q.ExecuteReaderAsync())
            {
                if (await r.ReadAsync())
                {
                    found = true;
                    number = SqliteRead.Str(r, "number", "");
                    partyId = SqliteRead.Int(r, "party_id");
                    type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
                    status = (InvoiceStatus)SqliteRead.Int(r, "status");
                    total = SqliteRead.Money(r, "total");
                    paid = SqliteRead.Money(r, "paid_amount");
                }
            }
            if (!found) return ServiceResult<int>.Fail("فاکتور انتخاب‌شده یافت نشد.");
            if (status != InvoiceStatus.Posted) return ServiceResult<int>.Fail("فاکتور لغو شده قابل تسویه نیست.");
            if (partyId != transaction.PartyId) return ServiceResult<int>.Fail("طرف حساب فاکتور با این تراکنش یکسان نیست.");
            var expected = type is InvoiceType.Sale or InvoiceType.PurchaseReturn
                ? CashTransactionType.Receipt : CashTransactionType.Payment;
            if (transaction.Type != expected)
                return ServiceResult<int>.Fail("نوع تراکنش با نوع فاکتور هم‌خوان نیست.");
            if (transaction.Amount > total - paid + 0.01m)
                return ServiceResult<int>.Fail("مبلغ از مانده فاکتور بیشتر است.");
            invoiceNumber = number;
            invoiceType = type;
        }

        var defaultKind = transaction.Type == CashTransactionType.Receipt ? "دریافت" : "پرداخت";
        var desc = string.IsNullOrWhiteSpace(transaction.Description)
            ? $"{(invoiceNumber is null ? $"{defaultKind} دستی" : $"{defaultKind} بابت فاکتور {invoiceNumber}")}"
            : transaction.Description!;
        (int TxId, int JournalId) result;
        var counterCode = invoiceType switch
        {
            InvoiceType.PurchaseReturn => "2101",
            InvoiceType.SaleReturn => "1103",
            _ => null
        };
        if (transaction.Type == CashTransactionType.Receipt)
            result = await TreasuryWriter.ReceiveAsync(c, tx, transaction.TransactionDate, transaction.PartyId.Value,
                transaction.Amount, account, invoiceId, null, null, desc, JournalSource.Transaction, null,
                counterAccountCode: counterCode ?? "1103");
        else
            result = await TreasuryWriter.PayAsync(c, tx, transaction.TransactionDate, transaction.PartyId.Value,
                transaction.Amount, account, invoiceId, null, null, desc, JournalSource.Transaction, null,
                counterAccountCode: counterCode ?? "2101");

        if (invoiceId is int settledInvoice)
        {
            var updateInvoice = c.CreateCommand();
            updateInvoice.Transaction = tx;
            updateInvoice.CommandText = "UPDATE invoices SET paid_amount = MIN(total, paid_amount + $amount) WHERE id=$id";
            updateInvoice.Parameters.AddWithValue("$amount", Money.Param(transaction.Amount));
            updateInvoice.Parameters.AddWithValue("$id", settledInvoice);
            await updateInvoice.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult<int>.Ok(result.TxId);
    }

    public async Task<ServiceResult> CreateTransferAsync(int? fromCashboxId, int? fromBankId,
        int? toCashboxId, int? toBankId, decimal amount, DateTime date, string? description)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (amount <= 0) return ServiceResult.Fail("مبلغ انتقال باید بزرگ‌تر از صفر باشد.");
        if (fromCashboxId is null && fromBankId is null) return ServiceResult.Fail("حساب مبدأ را انتخاب کنید.");
        if (toCashboxId is null && toBankId is null) return ServiceResult.Fail("حساب مقصد را انتخاب کنید.");
        if (fromCashboxId == toCashboxId && fromBankId == toBankId) return ServiceResult.Fail("مبدأ و مقصد نباید یکی باشند.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        try
        {
            await FiscalLock.EnsureOpenAsync(c, date, "ثبت انتقال");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
        var from = await TreasuryWriter.ResolveCashAccountAsync(c, tx, fromCashboxId, fromBankId);
        var to = await TreasuryWriter.ResolveCashAccountAsync(c, tx, toCashboxId, toBankId);
        if (from is null || to is null) return ServiceResult.Fail("حساب مبدأ یا مقصد معتبر نیست.");
        if (from.GlAccountId == to.GlAccountId) return ServiceResult.Fail("حساب مبدأ و مقصد یکسان است.");

        var desc = string.IsNullOrWhiteSpace(description) ? "انتقال بین حساب‌ها" : description!;
        var journalId = await LedgerWriter.PostAsync(c, tx, date, desc, JournalSource.Transaction, null,
            new[]
            {
                new LedgerLineData(to.GlAccountId, amount, 0m, Description: "حساب مقصد"),
                new LedgerLineData(from.GlAccountId, 0m, amount, Description: "حساب مبدأ")
            });

        var txId = await TreasuryWriter.InsertTransactionAsync(c, tx, date, CashTransactionType.Transfer,
            from.Method, null, null, null, null, from, to.CashboxId, to.BankId, amount, desc, null, journalId);
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<int>> UpdateManualAsync(CashTransaction transaction)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult<int>.Fail(AccessSession.DeniedMessage);
        if (transaction.Id <= 0) return ServiceResult<int>.Fail("تراکنش یافت نشد.");
        if (transaction.Type is not (CashTransactionType.Receipt or CashTransactionType.Payment))
            return ServiceResult<int>.Fail("فقط دریافت یا پرداخت دستی قابل ویرایش است.");
        if (transaction.Amount <= 0) return ServiceResult<int>.Fail("مبلغ باید بزرگ‌تر از صفر باشد.");
        if (transaction.PartyId is null or 0) return ServiceResult<int>.Fail("طرف حساب را انتخاب کنید.");
        if (transaction.CashboxId is null && transaction.BankAccountId is null)
            return ServiceResult<int>.Fail("صندوق یا حساب بانکی را انتخاب کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = """
            SELECT t.*, p.name AS party_name, i.number AS invoice_number, cb.name AS cashbox_name,
                   CASE WHEN b.id IS NULL THEN '' ELSE b.bank_name || ' - ' || b.name END AS bank_display,
                   e.status AS journal_status
            FROM cash_transactions t
            LEFT JOIN parties p ON p.id=t.party_id
            LEFT JOIN invoices i ON i.id=t.invoice_id
            LEFT JOIN cashboxes cb ON cb.id=t.cashbox_id
            LEFT JOIN banks b ON b.id=t.bank_id
            LEFT JOIN journal_entries e ON e.id=t.journal_entry_id
            WHERE t.id=$id;
            """;
        q.Parameters.AddWithValue("$id", transaction.Id);
        CashTransaction? old = null;
        int? journalId = null;
        int journalStatus = 0;
        await using (var r = await q.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return ServiceResult<int>.Fail("تراکنش یافت نشد.");
            old = Mappers.CashTransaction(r);
            journalId = old.JournalEntryId;
            journalStatus = SqliteRead.IntNull(r, "journal_status") ?? 0;
        }
        if (old.InvoiceId is not null || old.ChequeId is not null || old.InstallmentId is not null)
            return ServiceResult<int>.Fail("تراکنش مرتبط با فاکتور، چک یا قسط قابل ویرایش نیست.");

        try
        {
            await FiscalLock.EnsureOpenAsync(c, old.TransactionDate, "ویرایش تراکنش");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult<int>.Fail(ex.Message);
        }

        if (journalId is int jid && journalStatus == 1)
        {
            var lines = new List<LedgerLineData>();
            var lineCmd = c.CreateCommand();
            lineCmd.Transaction = tx;
            lineCmd.CommandText = "SELECT account_id, party_id, debit, credit, description FROM journal_lines WHERE entry_id=$id";
            lineCmd.Parameters.AddWithValue("$id", jid);
            await using (var lr = await lineCmd.ExecuteReaderAsync())
                while (await lr.ReadAsync())
                    lines.Add(new LedgerLineData(SqliteRead.Int(lr, "account_id"),
                        SqliteRead.Money(lr, "credit"), SqliteRead.Money(lr, "debit"),
                        SqliteRead.IntNull(lr, "party_id"), "برگشت ویرایش تراکنش " + old.Number));
            if (lines.Count > 0)
            {
                var number = await NumberSequence.NextAsync(c, tx,
                    NumberSequence.YearPrefix("JV", DateTime.Today), 5);
                await LedgerWriter.PostAsync(c, tx, DateTime.Today, "برگشت ویرایش تراکنش " + old.Number,
                    JournalSource.Transaction, old.Id, lines, number);
                var mark = c.CreateCommand();
                mark.Transaction = tx;
                mark.CommandText = "UPDATE journal_entries SET status=2 WHERE id=$id";
                mark.Parameters.AddWithValue("$id", jid);
                await mark.ExecuteNonQueryAsync();
            }
        }

        var del = c.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM cash_transactions WHERE id=$id";
        del.Parameters.AddWithValue("$id", old.Id);
        await del.ExecuteNonQueryAsync();

        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, transaction.CashboxId, transaction.BankAccountId);
        if (account is null) return ServiceResult<int>.Fail("حساب صندوق/بانک معتبر نیست.");
        var desc = string.IsNullOrWhiteSpace(transaction.Description)
            ? (transaction.Type == CashTransactionType.Receipt ? "دریافت دستی" : "پرداخت دستی")
            : transaction.Description!;
        (int TxId, int JournalId) result;
        if (transaction.Type == CashTransactionType.Receipt)
            result = await TreasuryWriter.ReceiveAsync(c, tx, transaction.TransactionDate, transaction.PartyId.Value,
                transaction.Amount, account, null, null, null, desc, JournalSource.Transaction, null);
        else
            result = await TreasuryWriter.PayAsync(c, tx, transaction.TransactionDate, transaction.PartyId.Value,
                transaction.Amount, account, null, null, null, desc, JournalSource.Transaction, null);
        await tx.CommitAsync();
        return ServiceResult<int>.Ok(result.TxId);
    }

    public async Task<ServiceResult> DeleteTransactionAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        var q = c.CreateCommand();
        q.Transaction = tx;
        q.CommandText = """
            SELECT t.*, p.name AS party_name, i.number AS invoice_number, cb.name AS cashbox_name,
                   CASE WHEN b.id IS NULL THEN '' ELSE b.bank_name || ' - ' || b.name END AS bank_display,
                   e.status AS journal_status, e.source_type AS journal_source
            FROM cash_transactions t
            LEFT JOIN parties p ON p.id=t.party_id
            LEFT JOIN invoices i ON i.id=t.invoice_id
            LEFT JOIN cashboxes cb ON cb.id=t.cashbox_id
            LEFT JOIN banks b ON b.id=t.bank_id
            LEFT JOIN journal_entries e ON e.id=t.journal_entry_id
            WHERE t.id=$id;
            """;
        q.Parameters.AddWithValue("$id", id);
        CashTransaction? row = null;
        int? journalId = null;
        int journalStatus = 0;
        int journalSource = 0;
        await using (var r = await q.ExecuteReaderAsync())
        {
            if (!await r.ReadAsync()) return ServiceResult.Fail("تراکنش یافت نشد.");
            row = Mappers.CashTransaction(r);
            journalId = row.JournalEntryId;
            journalStatus = SqliteRead.IntNull(r, "journal_status") ?? 0;
            journalSource = SqliteRead.IntNull(r, "journal_source") ?? 0;
        }
        if (row.ChequeId is not null || row.InstallmentId is not null)
            return ServiceResult.Fail("تراکنش مرتبط با چک یا قسط قابل حذف نیست.");
        if (row.InvoiceId is not null && journalSource != (int)JournalSource.Transaction)
            return ServiceResult.Fail("تراکنش مرتبط با فاکتور قابل حذف نیست.");

        try
        {
            await FiscalLock.EnsureOpenAsync(c, row!.TransactionDate, "حذف تراکنش");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail(ex.Message);
        }

        if (journalId is int jid && journalStatus == 1)
        {
            var lines = new List<LedgerLineData>();
            var lineCmd = c.CreateCommand();
            lineCmd.Transaction = tx;
            lineCmd.CommandText = "SELECT account_id, party_id, debit, credit, description FROM journal_lines WHERE entry_id=$id";
            lineCmd.Parameters.AddWithValue("$id", jid);
            await using (var lr = await lineCmd.ExecuteReaderAsync())
                while (await lr.ReadAsync())
                    lines.Add(new LedgerLineData(SqliteRead.Int(lr, "account_id"),
                        SqliteRead.Money(lr, "credit"), SqliteRead.Money(lr, "debit"),
                        SqliteRead.IntNull(lr, "party_id"), "برگشت تراکنش " + row.Number));
            if (lines.Count > 0)
            {
                var number = await NumberSequence.NextAsync(c, tx,
                    NumberSequence.YearPrefix("JV", DateTime.Today), 5);
                await LedgerWriter.PostAsync(c, tx, DateTime.Today, "برگشت تراکنش " + row.Number,
                    JournalSource.Transaction, row.Id, lines, number);
                var mark = c.CreateCommand();
                mark.Transaction = tx;
                mark.CommandText = "UPDATE journal_entries SET status=2 WHERE id=$id";
                mark.Parameters.AddWithValue("$id", jid);
                await mark.ExecuteNonQueryAsync();
            }
        }

        var del = c.CreateCommand();
        del.Transaction = tx;
        del.CommandText = "DELETE FROM cash_transactions WHERE id=$id";
        del.Parameters.AddWithValue("$id", id);
        await del.ExecuteNonQueryAsync();

        if (row.InvoiceId is int invoiceId)
        {
            var rollback = c.CreateCommand();
            rollback.Transaction = tx;
            rollback.CommandText = "UPDATE invoices SET paid_amount = MAX(0, paid_amount - $amount) WHERE id=$id";
            rollback.Parameters.AddWithValue("$amount", Money.Param(row.Amount));
            rollback.Parameters.AddWithValue("$id", invoiceId);
            await rollback.ExecuteNonQueryAsync();
        }

        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult<BankReconcileImportResult>> ImportStatementAsync(
        int bankId, IReadOnlyList<BankStatementLine> lines)
    {
        if (!AccessSession.Can(Permission.ManageTreasury))
            return ServiceResult<BankReconcileImportResult>.Fail(AccessSession.DeniedMessage);
        if (lines.Count == 0) return ServiceResult<BankReconcileImportResult>.Fail("فایل صورت‌حساب هیچ ردیفی ندارد.");

        await using var c = await _database.OpenAsync();
        var bankCheck = c.CreateCommand();
        bankCheck.CommandText = "SELECT COUNT(*) FROM banks WHERE id=$id";
        bankCheck.Parameters.AddWithValue("$id", bankId);
        if (Convert.ToInt32(await bankCheck.ExecuteScalarAsync()) == 0)
            return ServiceResult<BankReconcileImportResult>.Fail("حساب بانکی یافت نشد.");

        var txCmd = c.CreateCommand();
        txCmd.CommandText = """
            SELECT id, number, tx_date, type, amount, description, reconciled,
                   CASE WHEN bank_id = $bank THEN 1 ELSE 0 END AS is_source,
                   CASE WHEN counter_bank_id = $bank THEN 1 ELSE 0 END AS is_destination
            FROM cash_transactions
            WHERE bank_id = $bank OR counter_bank_id = $bank
            ORDER BY tx_date, id;
            """;
        txCmd.Parameters.AddWithValue("$bank", bankId);
        var candidates = new List<(int Id, DateTime Date, decimal Signed, bool Reconciled, string Description)>();
        await using (var r = await txCmd.ExecuteReaderAsync())
        {
            while (await r.ReadAsync())
            {
                var amount = SqliteRead.Money(r, "amount");
                var type = (CashTransactionType)SqliteRead.Int(r, "type");
                var isSource = SqliteRead.Int(r, "is_source") == 1;
                var isDestination = SqliteRead.Int(r, "is_destination") == 1;
                decimal signed;
                if (isSource)
                {
                    signed = type switch
                    {
                        CashTransactionType.Receipt or CashTransactionType.Deposit => amount,
                        _ => -amount
                    };
                }
                else
                {
                    signed = isDestination && type == CashTransactionType.Transfer ? amount : 0m;
                }
                candidates.Add((SqliteRead.Int(r, "id"), SqliteRead.Date(r, "tx_date"), signed,
                    SqliteRead.Int(r, "reconciled") == 1, SqliteRead.Str(r, "description", "")));
            }
        }

        var result = new BankReconcileImportResult { TotalLines = lines.Count };
        var used = new HashSet<int>();
        var now = SqliteRead.Iso(DateTime.Now);
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        foreach (var line in lines)
        {
            var match = candidates
                .Where(x => !x.Reconciled && !used.Contains(x.Id) &&
                            Math.Abs(x.Signed - line.Amount) < 0.01m &&
                            Math.Abs((x.Date.Date - line.Date.Date).TotalDays) <= 3)
                .OrderBy(x => Math.Abs((x.Date.Date - line.Date.Date).TotalDays))
                .ThenByDescending(x => ScoreDescription(x.Description, line.Description + " " + line.Reference))
                .FirstOrDefault();
            if (match.Id == 0) continue;

            var upd = c.CreateCommand();
            upd.Transaction = tx;
            upd.CommandText = "UPDATE cash_transactions SET reconciled=1, reconciled_at=$at WHERE id=$id;";
            upd.Parameters.AddWithValue("$at", now);
            upd.Parameters.AddWithValue("$id", match.Id);
            await upd.ExecuteNonQueryAsync();
            used.Add(match.Id);
            result.MatchedTransactionIds.Add(match.Id);
            result.MatchedCount++;
        }
        await tx.CommitAsync();
        return ServiceResult<BankReconcileImportResult>.Ok(result);
    }

    private static int ScoreDescription(string transactionDescription, string statementText)
    {
        if (string.IsNullOrWhiteSpace(statementText)) return 0;
        var text = FaText.NormalizeDigits(statementText).ToLowerInvariant();
        var desc = FaText.NormalizeDigits(transactionDescription).ToLowerInvariant();
        if (desc.Length == 0) return 0;
        if (text.Contains(desc)) return 3;
        var words = desc.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length >= 3).Take(4);
        return words.Count(w => text.Contains(w));
    }

    public async Task<ServiceResult> SetTransactionReconciledAsync(int transactionId, bool reconciled)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "UPDATE cash_transactions SET reconciled=$r, reconciled_at=$at WHERE id=$id;";
        cmd.Parameters.AddWithValue("$r", reconciled ? 1 : 0);
        cmd.Parameters.AddWithValue("$at", reconciled ? (object)SqliteRead.Iso(DateTime.Now) : DBNull.Value);
        cmd.Parameters.AddWithValue("$id", transactionId);
        var rows = await cmd.ExecuteNonQueryAsync();
        if (rows == 0) return ServiceResult.Fail("تراکنش یافت نشد.");
        return ServiceResult.Ok();
    }
    public async Task<ServiceResult> DeleteBankAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT gl_account_id FROM banks WHERE id=$id;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        var glValue = await cmd.ExecuteScalarAsync();
        if (glValue is null or DBNull) return ServiceResult.Fail("حساب بانکی یافت نشد.");
        var glId = Convert.ToInt32(glValue);
        var used = c.CreateCommand();
        used.CommandText = """
            SELECT (SELECT COUNT(*) FROM cash_transactions WHERE bank_id=$id)
                 + (SELECT COUNT(*) FROM cheques WHERE bank_account_id=$id OR deposit_bank_account_id=$id)
                 + (SELECT COUNT(*) FROM invoices WHERE bank_account_id=$id OR deposit_bank_account_id=$id)
                 + (SELECT COUNT(*) FROM invoice_cash_payments WHERE bank_account_id=$id)
                 + (SELECT COUNT(*) FROM journal_lines WHERE account_id=$gl);
            """;
        used.Parameters.AddWithValue("$id", id);
        used.Parameters.AddWithValue("$gl", glId);
        if (Convert.ToInt32(await used.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این حساب بانکی گردش یا سند مرتبط دارد و قابل حذف نیست.");

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        foreach (var sql in new[] { "DELETE FROM banks WHERE id=$id", "DELETE FROM accounts WHERE id=$gl" })
        {
            var d = c.CreateCommand();
            d.Transaction = tx;
            d.CommandText = sql;
            d.Parameters.AddWithValue("$id", id);
            d.Parameters.AddWithValue("$gl", glId);
            await d.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> DeleteCashboxAsync(int id)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT gl_account_id FROM cashboxes WHERE id=$id";
        cmd.Parameters.AddWithValue("$id", id);
        var glValue = await cmd.ExecuteScalarAsync();
        if (glValue is null or DBNull) return ServiceResult.Fail("صندوق یافت نشد.");
        var glId = Convert.ToInt32(glValue);
        var used = c.CreateCommand();
        used.CommandText = """
            SELECT (SELECT COUNT(*) FROM cash_transactions WHERE cashbox_id=$id OR counter_cashbox_id=$id)
                 + (SELECT COUNT(*) FROM invoices WHERE cashbox_id=$id OR down_payment_cashbox_id=$id)
                 + (SELECT COUNT(*) FROM invoice_cash_payments WHERE cashbox_id=$id)
                 + (SELECT COUNT(*) FROM journal_lines WHERE account_id=$gl);
            """;
        used.Parameters.AddWithValue("$id", id);
        used.Parameters.AddWithValue("$gl", glId);
        if (Convert.ToInt32(await used.ExecuteScalarAsync()) > 0)
            return ServiceResult.Fail("این صندوق گردش یا سند مرتبط دارد و قابل حذف نیست.");

        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        foreach (var sql in new[] { "DELETE FROM cashboxes WHERE id=$id", "DELETE FROM accounts WHERE id=$gl" })
        {
            var d = c.CreateCommand();
            d.Transaction = tx;
            d.CommandText = sql;
            d.Parameters.AddWithValue("$id", id);
            d.Parameters.AddWithValue("$gl", glId);
            await d.ExecuteNonQueryAsync();
        }
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> CreateExpenseAsync(int expenseAccountId, int? cashboxId, int? bankId,
        decimal amount, DateTime date, string description)
    {
        if (!AccessSession.Can(Permission.ManageTreasury)) return ServiceResult.Fail(AccessSession.DeniedMessage);
        if (amount <= 0) return ServiceResult.Fail("مبلغ هزینه باید بزرگ‌تر از صفر باشد.");
        if (expenseAccountId <= 0) return ServiceResult.Fail("حساب هزینه را انتخاب کنید.");
        if (string.IsNullOrWhiteSpace(description)) return ServiceResult.Fail("شرح هزینه الزامی است.");
        if (cashboxId is null && bankId is null) return ServiceResult.Fail("صندوق یا بانک پرداخت‌کننده را انتخاب کنید.");

        await using var c = await _database.OpenAsync();
        await using var tx = (SqliteTransaction)await c.BeginTransactionAsync();
        try
        {
            await FiscalLock.EnsureOpenAsync(c, date, "ثبت هزینه");
        }
        catch (InvalidOperationException ex)
        {
            return ServiceResult.Fail(ex.Message);
        }
        var account = await TreasuryWriter.ResolveCashAccountAsync(c, tx, cashboxId, bankId);
        if (account is null) return ServiceResult.Fail("حساب پرداخت معتبر نیست.");

        var journalId = await LedgerWriter.PostAsync(c, tx, date, description, JournalSource.Transaction, null,
            new[]
            {
                new LedgerLineData(expenseAccountId, amount, 0m, Description: description),
                new LedgerLineData(account.GlAccountId, 0m, amount, Description: "پرداخت هزینه")
            });
        await TreasuryWriter.InsertTransactionAsync(c, tx, date, CashTransactionType.Payment,
            account.Method, null, null, null, null, account, null, null, amount, description, null, journalId);
        await tx.CommitAsync();
        return ServiceResult.Ok();
    }
}
