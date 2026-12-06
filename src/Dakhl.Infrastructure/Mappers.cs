namespace Dakhl.Infrastructure;

internal static class Mappers
{
    public static Account Account(SqliteDataReader r)
    {
        var account = new Account
        {
            Id = SqliteRead.Int(r, "id"),
            Code = SqliteRead.Str(r, "code", ""),
            Name = SqliteRead.Str(r, "name", ""),
            Type = (AccountType)SqliteRead.Int(r, "type"),
            ParentId = SqliteRead.IntNull(r, "parent_id"),
            Level = SqliteRead.Int(r, "level"),
            IsPostable = SqliteRead.Bool(r, "is_postable"),
            IsActive = SqliteRead.Bool(r, "is_active"),
            Description = SqliteRead.Str(r, "description")
        };
        if (HasColumn(r, "balance")) account.Balance = SqliteRead.Dec(r, "balance");
        return account;
    }

    public static Party Party(SqliteDataReader r)
    {
        var party = new Party
        {
            Id = SqliteRead.Int(r, "id"),
            Code = SqliteRead.Str(r, "code", ""),
            Name = SqliteRead.Str(r, "name", ""),
            Type = (PartyType)SqliteRead.Int(r, "type"),
            NationalId = SqliteRead.Str(r, "national_id"),
            EconomicCode = SqliteRead.Str(r, "economic_code"),
            Phone = SqliteRead.Str(r, "phone"),
            Mobile = SqliteRead.Str(r, "mobile"),
            Email = SqliteRead.Str(r, "email"),
            Address = SqliteRead.Str(r, "address"),
            PostalCode = SqliteRead.Str(r, "postal_code"),
            CreditLimit = SqliteRead.Dec(r, "credit_limit"),
            OpeningBalance = SqliteRead.Dec(r, "opening_balance"),
            IsActive = SqliteRead.Bool(r, "is_active"),
            Notes = SqliteRead.Str(r, "notes"),
            CreatedAt = SqliteRead.Date(r, "created_at")
        };
        if (HasColumn(r, "receivable")) party.Receivable = SqliteRead.Dec(r, "receivable");
        if (HasColumn(r, "payable")) party.Payable = SqliteRead.Dec(r, "payable");
        return party;
    }

    public static Product Product(SqliteDataReader r)
    {
        return new Product
        {
            Id = SqliteRead.Int(r, "id"),
            Code = SqliteRead.Str(r, "code", ""),
            Name = SqliteRead.Str(r, "name", ""),
            Unit = SqliteRead.Str(r, "unit"),
            Category = SqliteRead.Str(r, "category"),
            Barcode = SqliteRead.Str(r, "barcode"),
            SalePrice = SqliteRead.Dec(r, "sale_price"),
            PurchasePrice = SqliteRead.Dec(r, "purchase_price"),
            TaxRate = SqliteRead.Dec(r, "tax_rate"),
            IsService = SqliteRead.Bool(r, "is_service"),
            IsActive = SqliteRead.Bool(r, "is_active"),
            SalesAccountId = SqliteRead.IntNull(r, "sales_account_id"),
            PurchaseAccountId = SqliteRead.IntNull(r, "purchase_account_id"),
            SalesAccountName = SqliteRead.Str(r, "sales_account_name", ""),
            PurchaseAccountName = SqliteRead.Str(r, "purchase_account_name", ""),
            Notes = SqliteRead.Str(r, "notes"),
            CreatedAt = SqliteRead.Date(r, "created_at")
        };
    }

    public static JournalEntry Journal(SqliteDataReader r)
    {
        return new JournalEntry
        {
            Id = SqliteRead.Int(r, "id"),
            Number = SqliteRead.Str(r, "number", ""),
            EntryDate = SqliteRead.Date(r, "entry_date"),
            Description = SqliteRead.Str(r, "description", ""),
            Source = (JournalSource)SqliteRead.Int(r, "source_type"),
            SourceId = SqliteRead.IntNull(r, "source_id"),
            Status = (JournalStatus)SqliteRead.Int(r, "status"),
            CreatedAt = SqliteRead.Date(r, "created_at"),
            PostedAt = SqliteRead.DateNull(r, "posted_at")
        };
    }

    public static JournalLine JournalLine(SqliteDataReader r)
    {
        return new JournalLine
        {
            Id = SqliteRead.Int(r, "id"),
            EntryId = SqliteRead.Int(r, "entry_id"),
            AccountId = SqliteRead.Int(r, "account_id"),
            AccountCode = SqliteRead.Str(r, "account_code", ""),
            AccountName = SqliteRead.Str(r, "account_name", ""),
            PartyId = SqliteRead.IntNull(r, "party_id"),
            PartyName = SqliteRead.Str(r, "party_name"),
            Debit = SqliteRead.Dec(r, "debit"),
            Credit = SqliteRead.Dec(r, "credit"),
            Description = SqliteRead.Str(r, "line_description")
        };
    }

    public static Invoice Invoice(SqliteDataReader r)
    {
        return new Invoice
        {
            Id = SqliteRead.Int(r, "id"),
            Number = SqliteRead.Str(r, "number", ""),
            Type = (InvoiceType)SqliteRead.Int(r, "invoice_type"),
            InvoiceDate = SqliteRead.Date(r, "invoice_date"),
            DueDate = SqliteRead.DateNull(r, "due_date"),
            PartyId = SqliteRead.Int(r, "party_id"),
            PartyName = SqliteRead.Str(r, "party_name", ""),
            PaymentType = (PaymentType)SqliteRead.Int(r, "payment_type"),
            CashboxId = SqliteRead.IntNull(r, "cashbox_id"),
            BankAccountId = SqliteRead.IntNull(r, "bank_account_id"),
            Description = SqliteRead.Str(r, "description"),
            Subtotal = SqliteRead.Dec(r, "subtotal"),
            TaxAmount = SqliteRead.Dec(r, "tax_amount"),
            Total = SqliteRead.Dec(r, "total"),
            PaidAmount = SqliteRead.Dec(r, "paid_amount"),
            Status = (InvoiceStatus)SqliteRead.Int(r, "status"),
            JournalEntryId = SqliteRead.IntNull(r, "journal_entry_id"),
            CreatedAt = SqliteRead.Date(r, "created_at"),
            ChequeNumber = SqliteRead.Str(r, "cheque_number"),
            ChequeSerial = SqliteRead.Str(r, "cheque_serial"),
            ChequeBankName = SqliteRead.Str(r, "cheque_bank_name"),
            ChequeAccountNumber = SqliteRead.Str(r, "cheque_account_number"),
            ChequeDueDate = SqliteRead.DateNull(r, "cheque_due_date"),
            DepositBankAccountId = SqliteRead.IntNull(r, "deposit_bank_account_id"),
            InstallmentCount = SqliteRead.Int(r, "installment_count"),
            FirstInstallmentDate = SqliteRead.DateNull(r, "first_installment_date"),
            DownPayment = SqliteRead.Dec(r, "down_payment"),
            DownPaymentCashboxId = SqliteRead.IntNull(r, "down_payment_cashbox_id"),
            DownPaymentBankAccountId = SqliteRead.IntNull(r, "down_payment_bank_account_id"),
            CashAmount = SqliteRead.Dec(r, "cash_amount"),
            ChequeAmount = SqliteRead.Dec(r, "cheque_amount"),
            InstallmentAmount = SqliteRead.Dec(r, "installment_amount")
        };
    }

    public static InvoiceLine InvoiceLine(SqliteDataReader r)
    {
        return new InvoiceLine
        {
            Id = SqliteRead.Int(r, "id"),
            InvoiceId = SqliteRead.Int(r, "invoice_id"),
            ProductId = SqliteRead.IntNull(r, "product_id"),
            ProductName = SqliteRead.Str(r, "product_name"),
            Description = SqliteRead.Str(r, "description", ""),
            Quantity = SqliteRead.Dec(r, "quantity"),
            UnitPrice = SqliteRead.Dec(r, "unit_price"),
            Discount = SqliteRead.Dec(r, "discount"),
            TaxRate = SqliteRead.Dec(r, "tax_rate"),
            AccountId = SqliteRead.Int(r, "account_id"),
            AccountName = SqliteRead.Str(r, "account_name", "")
        };
    }

    public static Cheque Cheque(SqliteDataReader r)
    {
        return new Cheque
        {
            Id = SqliteRead.Int(r, "id"),
            Number = SqliteRead.Str(r, "number", ""),
            Serial = SqliteRead.Str(r, "serial"),
            Direction = (ChequeDirection)SqliteRead.Int(r, "direction"),
            Status = (ChequeStatus)SqliteRead.Int(r, "status"),
            PartyId = SqliteRead.IntNull(r, "party_id"),
            PartyName = SqliteRead.Str(r, "party_name", ""),
            BankName = SqliteRead.Str(r, "bank_name", ""),
            AccountNumber = SqliteRead.Str(r, "account_number"),
            Amount = SqliteRead.Dec(r, "amount"),
            IssueDate = SqliteRead.Date(r, "issue_date"),
            DueDate = SqliteRead.Date(r, "due_date"),
            InvoiceId = SqliteRead.IntNull(r, "invoice_id"),
            InvoiceNumber = SqliteRead.Str(r, "invoice_number"),
            InstallmentId = SqliteRead.IntNull(r, "installment_id"),
            BankAccountId = SqliteRead.IntNull(r, "bank_account_id"),
            Description = SqliteRead.Str(r, "description"),
            JournalEntryId = SqliteRead.IntNull(r, "journal_entry_id"),
            SettlementJournalId = SqliteRead.IntNull(r, "settlement_journal_id"),
            CreatedAt = SqliteRead.Date(r, "created_at"),
            SettledAt = SqliteRead.DateNull(r, "settled_at")
        };
    }

    public static BankAccount Bank(SqliteDataReader r)
    {
        return new BankAccount
        {
            Id = SqliteRead.Int(r, "id"),
            Name = SqliteRead.Str(r, "name", ""),
            BankName = SqliteRead.Str(r, "bank_name", ""),
            AccountNumber = SqliteRead.Str(r, "account_number"),
            Branch = SqliteRead.Str(r, "branch"),
            Iban = SqliteRead.Str(r, "iban"),
            GlAccountId = SqliteRead.Int(r, "gl_account_id"),
            GlAccountName = SqliteRead.Str(r, "gl_account_name"),
            OpeningBalance = SqliteRead.Dec(r, "opening_balance"),
            IsActive = SqliteRead.Bool(r, "is_active"),
            Notes = SqliteRead.Str(r, "notes"),
            Balance = HasColumn(r, "balance") ? SqliteRead.Dec(r, "balance") : 0
        };
    }

    public static Cashbox Cashbox(SqliteDataReader r)
    {
        return new Cashbox
        {
            Id = SqliteRead.Int(r, "id"),
            Name = SqliteRead.Str(r, "name", ""),
            Responsible = SqliteRead.Str(r, "responsible"),
            GlAccountId = SqliteRead.Int(r, "gl_account_id"),
            GlAccountName = SqliteRead.Str(r, "gl_account_name"),
            OpeningBalance = SqliteRead.Dec(r, "opening_balance"),
            IsActive = SqliteRead.Bool(r, "is_active"),
            Notes = SqliteRead.Str(r, "notes"),
            Balance = HasColumn(r, "balance") ? SqliteRead.Dec(r, "balance") : 0
        };
    }

    public static InstallmentPlan Plan(SqliteDataReader r)
    {
        return new InstallmentPlan
        {
            Id = SqliteRead.Int(r, "id"),
            Number = SqliteRead.Str(r, "number", ""),
            InvoiceId = SqliteRead.Int(r, "invoice_id"),
            InvoiceNumber = SqliteRead.Str(r, "invoice_number"),
            PartyId = SqliteRead.Int(r, "party_id"),
            PartyName = SqliteRead.Str(r, "party_name", ""),
            Direction = (ChequeDirection)SqliteRead.Int(r, "direction"),
            TotalAmount = SqliteRead.Dec(r, "total_amount"),
            DownPayment = SqliteRead.Dec(r, "down_payment"),
            FinancedAmount = SqliteRead.Dec(r, "financed_amount"),
            InstallmentCount = SqliteRead.Int(r, "installment_count"),
            StartDate = SqliteRead.Date(r, "start_date"),
            Status = (InstallmentPlanStatus)SqliteRead.Int(r, "status"),
            CreatedAt = SqliteRead.Date(r, "created_at")
        };
    }

    public static Installment Installment(SqliteDataReader r)
    {
        var paid = SqliteRead.Dec(r, "paid_amount");
        var amount = SqliteRead.Dec(r, "amount");
        var status = (InstallmentStatus)SqliteRead.Int(r, "status");
        var due = SqliteRead.Date(r, "due_date");
        if (status == InstallmentStatus.Pending && due.Date < DateTime.Today)
            status = InstallmentStatus.Overdue;
        return new Installment
        {
            Id = SqliteRead.Int(r, "id"),
            PlanId = SqliteRead.Int(r, "plan_id"),
            PlanNumber = HasColumn(r, "plan_number") ? SqliteRead.Str(r, "plan_number") : null,
            PartyName = HasColumn(r, "party_name") ? SqliteRead.Str(r, "party_name") : null,
            Sequence = SqliteRead.Int(r, "sequence"),
            DueDate = due,
            Amount = amount,
            PaidAmount = paid,
            Status = status,
            PaidDate = SqliteRead.DateNull(r, "paid_date"),
            ChequeId = SqliteRead.IntNull(r, "cheque_id"),
            JournalEntryId = SqliteRead.IntNull(r, "journal_entry_id")
        };
    }

    public static CashTransaction CashTransaction(SqliteDataReader r)
    {
        return new CashTransaction
        {
            Id = SqliteRead.Int(r, "id"),
            Number = SqliteRead.Str(r, "number", ""),
            TransactionDate = SqliteRead.Date(r, "tx_date"),
            Type = (CashTransactionType)SqliteRead.Int(r, "type"),
            Method = (PaymentMethod)SqliteRead.Int(r, "method"),
            PartyId = SqliteRead.IntNull(r, "party_id"),
            PartyName = SqliteRead.Str(r, "party_name", ""),
            InvoiceId = SqliteRead.IntNull(r, "invoice_id"),
            InvoiceNumber = SqliteRead.Str(r, "invoice_number"),
            ChequeId = SqliteRead.IntNull(r, "cheque_id"),
            InstallmentId = SqliteRead.IntNull(r, "installment_id"),
            CashboxId = SqliteRead.IntNull(r, "cashbox_id"),
            CashboxName = SqliteRead.Str(r, "cashbox_name", ""),
            BankAccountId = SqliteRead.IntNull(r, "bank_id"),
            BankName = SqliteRead.Str(r, "bank_display", ""),
            CounterCashboxId = SqliteRead.IntNull(r, "counter_cashbox_id"),
            CounterBankAccountId = SqliteRead.IntNull(r, "counter_bank_id"),
            Amount = SqliteRead.Dec(r, "amount"),
            Description = SqliteRead.Str(r, "description"),
            Reference = SqliteRead.Str(r, "reference"),
            JournalEntryId = SqliteRead.IntNull(r, "journal_entry_id"),
            CreatedAt = SqliteRead.Date(r, "created_at")
        };
    }

    private static bool HasColumn(SqliteDataReader reader, string name)
    {
        for (var i = 0; i < reader.FieldCount; i++)
            if (string.Equals(reader.GetName(i), name, StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
