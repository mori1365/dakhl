using Dakhl.Application;
using Dakhl.Domain;
using Dakhl.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dakhl.Tests;

public sealed class ServiceIntegrationTests
{
    [Fact]
    public async Task CashInvoice_PostsBalancedLedger_AndSettlesPartyAccount()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-CUSTOMER",
            Name = "Test Customer",
            Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var revenueId = await AccountIdAsync(database, "4101");

        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Cash,
            CashboxId = cashbox.Id,
            Description = "Integration test sale",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Consulting service",
                    Quantity = 1,
                    UnitPrice = 1_000_000m,
                    TaxRate = 10,
                    AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);

        Assert.True(created.Success, created.Error);
        Assert.Equal(1_100_000m, invoice.Total);
        Assert.Equal(1_100_000m, invoice.PaidAmount);

        var stored = await invoices.GetByIdAsync(invoice.Id);
        Assert.NotNull(stored);
        Assert.Equal(InvoiceStatus.Posted, stored!.Status);
        Assert.Equal(InvoiceType.Sale, stored.Type);
        Assert.Single(stored.Lines);
        Assert.Equal(1_100_000m, stored.Total);

        // Cash is debited, revenue and tax are credited, and the receivable
        // created by the sale is fully settled by the cash movement.
        Assert.Equal(1_100_000m, await accounts.GetBalanceAsync(cashbox.GlAccountId));
        Assert.Equal(-1_000_000m, await accounts.GetBalanceAsync(revenueId));
        var taxId = await AccountIdAsync(database, "2102");
        Assert.Equal(-100_000m, await accounts.GetBalanceAsync(taxId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));

        var statement = await parties.GetStatementAsync(saved.Value, DateTime.Today.AddDays(-1), DateTime.Today);
        Assert.Equal(0m, statement.Sum(x => x.Debit - x.Credit));

        var paymentRows = await ScalarAsync(database,
            "SELECT COUNT(*) FROM invoice_cash_payments WHERE invoice_id=$id", invoice.Id);
        Assert.Equal(1L, Convert.ToInt64(paymentRows));
    }

    [Fact]
    public async Task ChequeInvoice_CreatesPendingCheque_AndShowsItInReminders()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-CHEQUE",
            Name = "Cheque Customer",
            Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var revenueId = await AccountIdAsync(database, "4101");
        var dueDate = DateTime.Today.AddDays(4);
        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Cheque,
            ChequeNumber = "CH-INTEGRATION",
            ChequeBankName = "Test Bank",
            ChequeDueDate = dueDate,
            Description = "Cheque integration test",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Equipment",
                    Quantity = 2,
                    UnitPrice = 500_000m,
                    TaxRate = 0,
                    AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);

        Assert.True(created.Success, created.Error);
        Assert.Equal(1_000_000m, invoice.Total);

        var chequeCount = await ScalarAsync(database,
            "SELECT COUNT(*) FROM cheques WHERE invoice_id=$id AND status=1",
            invoice.Id);
        Assert.Equal(1L, Convert.ToInt64(chequeCount));

        // The sale stays on the receivable account until the cheque clears.
        var receivableId = await AccountIdAsync(database, "1103");
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(receivableId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));

        var reminders = await new ReminderService(database).GetAsync(7);
        var reminder = Assert.Single(reminders.Items, x => x.Title.Contains("CH-INTEGRATION"));
        Assert.False(reminder.IsOverdue);
        Assert.Equal(1_000_000m, reminder.Amount);
    }

    [Fact]
    public async Task TreasuryExpense_PostsBalancedEntry_AndReducesCash()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var accounts = new AccountService(database);
        var treasury = new TreasuryService(database);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var expenseAccountId = await AccountIdAsync(database, "5103");

        var result = await treasury.CreateExpenseAsync(
            expenseAccountId, cashbox.Id, null, 250_000m, DateTime.Today, "Integration expense");

        Assert.True(result.Success, result.Error);
        Assert.Equal(-250_000m, await accounts.GetBalanceAsync(cashbox.GlAccountId));
        Assert.Equal(250_000m, await accounts.GetBalanceAsync(expenseAccountId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task Schema_CreatesRelationshipIndexes_AndRestoresMissingOnes()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();

        var expected = new[]
        {
            "ix_journal_lines_entry",
            "ix_journal_status_date",
            "ix_invoices_type_status_date",
            "ix_invoice_lines_product",
            "ix_cheques_party",
            "ix_cheques_invoice",
            "ix_cheques_status_due",
            "ix_installment_plans_party",
            "ix_installments_status_due",
            "ix_cash_tx_party",
            "ix_cash_tx_bank",
            "ix_cash_tx_cashbox",
            "ix_parties_type_active",
            "ix_products_active",
            "ix_banks_active",
            "ix_cashboxes_active",
            "ix_cash_tx_reconciled"
        };

        var indexes = await IndexNamesAsync(database);
        foreach (var name in expected)
            Assert.Contains(name, indexes);

        // Existing databases pick the new indexes up on their next start.
        await ExecuteAsync(database, "DROP INDEX ix_journal_lines_entry;");
        await initializer.InitializeAsync();
        Assert.Contains("ix_journal_lines_entry", await IndexNamesAsync(database));
    }

    [Fact]
    public async Task StartupMigration_ClearsGeneratedPartyLinks_ButKeepsManualAndControlAccounts()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();

        await ExecuteAsync(database, """
            INSERT INTO parties(code, name, type, created_at) VALUES('MIG-PARTY', 'Migration Party', 1, '2026-01-01');
            INSERT INTO journal_entries(number, entry_date, description, source_type, status, created_at)
                VALUES('JV-AUTO-MIG', '2026-01-01', 'generated', 3, 1, '2026-01-01');
            INSERT INTO journal_entries(number, entry_date, description, source_type, status, created_at)
                VALUES('JV-MANUAL-MIG', '2026-01-01', 'manual', 1, 1, '2026-01-01');
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='110101'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 100000, 0
                FROM journal_entries WHERE number='JV-AUTO-MIG';
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='1103'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 0, 100000
                FROM journal_entries WHERE number='JV-AUTO-MIG';
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='4101'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 0, 100000
                FROM journal_entries WHERE number='JV-AUTO-MIG';
            INSERT INTO journal_lines(entry_id, account_id, party_id, debit, credit)
                SELECT id, (SELECT id FROM accounts WHERE code='4101'),
                       (SELECT id FROM parties WHERE code='MIG-PARTY'), 0, 50000
                FROM journal_entries WHERE number='JV-MANUAL-MIG';
            DELETE FROM schema_migrations WHERE version=3;
            """);

        await initializer.InitializeAsync();

        Assert.Equal(0L, await PartyLineCountAsync(database, "JV-AUTO-MIG", "110101"));
        Assert.Equal(1L, await PartyLineCountAsync(database, "JV-AUTO-MIG", "1103"));
        Assert.Equal(0L, await PartyLineCountAsync(database, "JV-AUTO-MIG", "4101"));
        Assert.Equal(1L, await PartyLineCountAsync(database, "JV-MANUAL-MIG", "4101"));
    }

    [Fact]
    public void PersianCalendar_HandlesMonthRangesAndYearBoundaries()
    {
        // 2024-03-20 is 1 Farvardin 1403.
        Assert.Equal("1403/01/01", PersianDateUtil.Format(new DateTime(2024, 3, 20)));

        var (farvardinStart, farvardinEnd) = PersianDateUtil.MonthRange(1403, 1);
        Assert.Equal(31, (farvardinEnd - farvardinStart).Days + 1);
        Assert.Equal(1, PersianDateUtil.Day(farvardinStart));

        var (mehrStart, mehrEnd) = PersianDateUtil.MonthRange(1403, 7);
        Assert.Equal(30, (mehrEnd - mehrStart).Days + 1);

        var nextMonth = PersianDateUtil.AddMonths(farvardinStart, 1);
        Assert.Equal(2, PersianDateUtil.Month(nextMonth));
        Assert.Equal(1, PersianDateUtil.Day(nextMonth));

        var startOfMonth = PersianDateUtil.StartOfMonth(new DateTime(2024, 3, 25));
        Assert.Equal(farvardinStart, startOfMonth);
        Assert.Equal(PersianDateUtil.EndOfMonth(startOfMonth), farvardinEnd);
    }

    [Fact]
    public async Task CreditInvoice_SettlesFromTreasury_AndTracksRemaining()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-CREDIT", Name = "Credit Customer", Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var revenueId = await AccountIdAsync(database, "4101");
        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Credit,
            Description = "Credit sale",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Service", Quantity = 1, UnitPrice = 1_000_000m,
                    TaxRate = 0, AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);
        Assert.True(created.Success, created.Error);
        Assert.Equal(0m, invoice.PaidAmount);
        Assert.Equal(1_000_000m, invoice.Remaining);

        var receivableId = await AccountIdAsync(database, "1103");
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(receivableId));

        var first = await treasury.CreateManualAsync(new CashTransaction
        {
            Type = CashTransactionType.Receipt,
            TransactionDate = DateTime.Today,
            PartyId = saved.Value,
            InvoiceId = invoice.Id,
            CashboxId = cashbox.Id,
            Amount = 400_000m,
            Description = "Partial settlement"
        });
        Assert.True(first.Success, first.Error);

        var partial = await invoices.GetByIdAsync(invoice.Id);
        Assert.Equal(400_000m, partial!.PaidAmount);
        Assert.Equal(600_000m, partial.Remaining);
        Assert.Equal(600_000m, await accounts.GetBalanceAsync(receivableId));

        var overpay = await treasury.CreateManualAsync(new CashTransaction
        {
            Type = CashTransactionType.Receipt,
            TransactionDate = DateTime.Today,
            PartyId = saved.Value,
            InvoiceId = invoice.Id,
            CashboxId = cashbox.Id,
            Amount = 700_000m,
            Description = "Overpay"
        });
        Assert.False(overpay.Success);

        var second = await treasury.CreateManualAsync(new CashTransaction
        {
            Type = CashTransactionType.Receipt,
            TransactionDate = DateTime.Today,
            PartyId = saved.Value,
            InvoiceId = invoice.Id,
            CashboxId = cashbox.Id,
            Amount = 600_000m,
            Description = "Final settlement"
        });
        Assert.True(second.Success, second.Error);
        var settled = await invoices.GetByIdAsync(invoice.Id);
        Assert.Equal(1_000_000m, settled!.PaidAmount);
        Assert.Equal(0m, settled.Remaining);
        Assert.Equal(0m, await accounts.GetBalanceAsync(receivableId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task SaleReturn_PostsReversedLedger_AndRefundsFromTreasury()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-RETURN", Name = "Return Customer", Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var revenueId = await AccountIdAsync(database, "4101");
        var invoice = new Invoice
        {
            Type = InvoiceType.SaleReturn,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            Description = "Sale return",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Returned goods", Quantity = 1, UnitPrice = 1_000_000m,
                    TaxRate = 10, AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);
        Assert.True(created.Success, created.Error);
        Assert.Equal(1_100_000m, invoice.Total);
        Assert.Equal(PaymentType.Credit, invoice.PaymentType);
        Assert.Equal(0m, invoice.PaidAmount);

        // Reversal of a sale: revenue and tax are debited, the receivable is credited.
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(revenueId));
        Assert.Equal(100_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "2102")));
        var receivableId = await AccountIdAsync(database, "1103");
        Assert.Equal(-1_100_000m, await accounts.GetBalanceAsync(receivableId));

        var refund = await treasury.CreateManualAsync(new CashTransaction
        {
            Type = CashTransactionType.Payment,
            TransactionDate = DateTime.Today,
            PartyId = saved.Value,
            InvoiceId = invoice.Id,
            CashboxId = cashbox.Id,
            Amount = 1_100_000m,
            Description = "Refund sale return"
        });
        Assert.True(refund.Success, refund.Error);

        var stored = await invoices.GetByIdAsync(invoice.Id);
        Assert.Equal(1_100_000m, stored!.PaidAmount);
        Assert.Equal(0m, stored.Remaining);
        Assert.Equal(0m, await accounts.GetBalanceAsync(receivableId));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task InvoiceLevelDiscount_ReducesTotalAndRevenuePosting()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);

        var saved = await parties.SaveAsync(new Party
        {
            Code = "TEST-DISCOUNT", Name = "Discount Customer", Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);
        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var revenueId = await AccountIdAsync(database, "4101");

        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Cash,
            CashboxId = cashbox.Id,
            DiscountTotal = 100_000m,
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Service", Quantity = 1, UnitPrice = 1_000_000m,
                    TaxRate = 10, AccountId = revenueId
                }
            }
        };

        var created = await invoices.CreateAsync(invoice);
        Assert.True(created.Success, created.Error);
        Assert.Equal(1_000_000m, invoice.Subtotal);
        Assert.Equal(100_000m, invoice.DiscountTotal);
        Assert.Equal(100_000m, invoice.TaxAmount);
        Assert.Equal(1_000_000m, invoice.Total);

        var stored = await invoices.GetByIdAsync(invoice.Id);
        Assert.Equal(100_000m, stored!.DiscountTotal);
        Assert.Equal(1_000_000m, stored.Total);

        // Revenue receives the net amount after the invoice-level discount.
        Assert.Equal(-900_000m, await accounts.GetBalanceAsync(revenueId));
        Assert.Equal(-100_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "2102")));
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(cashbox.GlAccountId));
    }

    [Fact]
    public async Task VatReport_AggregatesOutputAndInput_AndIncludesReturns()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);

        var customer = await parties.SaveAsync(new Party
        { Code = "VAT-CUSTOMER", Name = "VAT Customer", Type = PartyType.Customer });
        var supplier = await parties.SaveAsync(new Party
        { Code = "VAT-SUPPLIER", Name = "VAT Supplier", Type = PartyType.Supplier });
        Assert.True(customer.Success, customer.Error);
        Assert.True(supplier.Success, supplier.Error);

        var revenueId = await AccountIdAsync(database, "4101");
        var expenseId = await AccountIdAsync(database, "5101");

        async Task CreateAsync(InvoiceType type, int partyId, decimal amount, int accountId)
        {
            var result = await invoices.CreateAsync(new Invoice
            {
                Type = type,
                InvoiceDate = DateTime.Today,
                PartyId = partyId,
                PaymentType = PaymentType.Credit,
                Lines =
                {
                    new InvoiceLine
                    {
                        Description = type.ToString(), Quantity = 1, UnitPrice = amount,
                        TaxRate = 10, AccountId = accountId
                    }
                }
            });
            Assert.True(result.Success, result.Error);
        }

        await CreateAsync(InvoiceType.Sale, customer.Value, 1_000_000m, revenueId);
        await CreateAsync(InvoiceType.Purchase, supplier.Value, 2_000_000m, expenseId);
        await CreateAsync(InvoiceType.SaleReturn, customer.Value, 500_000m, revenueId);

        var report = await accounts.GetVatReportAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(50_000m, report.OutputTax);
        Assert.Equal(200_000m, report.InputTax);
        Assert.Equal(-150_000m, report.Payable);
        Assert.Equal(500_000m, report.SalesBase);
        Assert.Equal(2_000_000m, report.PurchaseBase);
        Assert.Equal(3, report.Rows.Count);
        Assert.Equal(1, report.Rows.Count(x => x.IsReturn));
    }

    [Fact]
    public async Task InvoiceUpdate_ReversesOldJournal_AndRepostsNewAmounts()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);

        var saved = await parties.SaveAsync(new Party
        { Code = "TEST-EDIT", Name = "Edit Customer", Type = PartyType.Customer });
        Assert.True(saved.Success, saved.Error);
        var revenueId = await AccountIdAsync(database, "4101");

        var original = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Editable", Quantity = 1, UnitPrice = 1_000_000m,
                    TaxRate = 0, AccountId = revenueId
                }
            }
        };
        var created = await invoices.CreateAsync(original);
        Assert.True(created.Success, created.Error);
        var oldJournal = original.JournalEntryId;

        var loaded = await invoices.GetByIdAsync(original.Id);
        loaded!.Lines[0].Quantity = 2;
        var updated = await invoices.UpdateAsync(loaded);
        Assert.True(updated.Success, updated.Error);

        var stored = await invoices.GetByIdAsync(original.Id);
        Assert.Equal(original.Number, stored!.Number);
        Assert.Equal(2_000_000m, stored.Total);
        Assert.Equal(-2_000_000m, await accounts.GetBalanceAsync(revenueId));
        Assert.Equal(2_000_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1103")));

        if (oldJournal is int journalId)
            Assert.Equal(2L, Convert.ToInt64(await ScalarAsync(database,
                "SELECT status FROM journal_entries WHERE id=$id", journalId)));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task AgingReport_BucketsReceivablesAndPayablesByDueDate()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);

        var customer = await parties.SaveAsync(new Party
        { Code = "AGING-C", Name = "Aging Customer", Type = PartyType.Customer });
        var supplier = await parties.SaveAsync(new Party
        { Code = "AGING-S", Name = "Aging Supplier", Type = PartyType.Supplier });
        Assert.True(customer.Success, customer.Error);
        Assert.True(supplier.Success, supplier.Error);

        var revenueId = await AccountIdAsync(database, "4101");
        var expenseId = await AccountIdAsync(database, "5101");

        async Task CreateCreditAsync(InvoiceType type, int partyId, int accountId, decimal amount, DateTime due)
        {
            var result = await invoices.CreateAsync(new Invoice
            {
                Type = type, InvoiceDate = DateTime.Today.AddDays(-120), DueDate = due,
                PartyId = partyId, PaymentType = PaymentType.Credit,
                Lines = { new InvoiceLine { Description = "Aging", Quantity = 1, UnitPrice = amount, TaxRate = 0, AccountId = accountId } }
            });
            Assert.True(result.Success, result.Error);
        }

        await CreateCreditAsync(InvoiceType.Sale, customer.Value, revenueId, 1_000_000m, DateTime.Today.AddDays(5));
        await CreateCreditAsync(InvoiceType.Sale, customer.Value, revenueId, 500_000m, DateTime.Today.AddDays(-10));
        await CreateCreditAsync(InvoiceType.Sale, customer.Value, revenueId, 250_000m, DateTime.Today.AddDays(-45));
        await CreateCreditAsync(InvoiceType.Purchase, supplier.Value, expenseId, 2_000_000m, DateTime.Today.AddDays(-100));

        var report = await accounts.GetAgingReportAsync(DateTime.Today);
        var receivable = Assert.Single(report.Receivables, x => x.PartyId == customer.Value);
        Assert.Equal(1_000_000m, receivable.Current);
        Assert.Equal(500_000m, receivable.Days1To30);
        Assert.Equal(250_000m, receivable.Days31To60);
        Assert.Equal(0m, receivable.Days61To90);
        Assert.Equal(1_750_000m, receivable.Total);

        var payable = Assert.Single(report.Payables, x => x.PartyId == supplier.Value);
        Assert.Equal(2_000_000m, payable.Over90);
        Assert.Equal(2_000_000m, payable.Total);
    }

    [Fact]
    public async Task SalesReport_SplitsByCustomerAndProduct_AndNetsReturns()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);

        var customer = await parties.SaveAsync(new Party
        { Code = "SALES-C", Name = "Sales Customer", Type = PartyType.Customer });
        Assert.True(customer.Success, customer.Error);
        var revenueId = await AccountIdAsync(database, "4101");

        var sale = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Sale, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            PaymentType = PaymentType.Credit, DiscountTotal = 50_000m,
            Lines =
            {
                new InvoiceLine { Description = "Product A", Quantity = 2, UnitPrice = 100_000m, TaxRate = 0, AccountId = revenueId },
                new InvoiceLine { Description = "Product B", Quantity = 1, UnitPrice = 300_000m, TaxRate = 0, AccountId = revenueId }
            }
        });
        Assert.True(sale.Success, sale.Error);

        var saleReturn = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.SaleReturn, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            Lines = { new InvoiceLine { Description = "Product A", Quantity = 1, UnitPrice = 100_000m, TaxRate = 0, AccountId = revenueId } }
        });
        Assert.True(saleReturn.Success, saleReturn.Error);

        var report = await accounts.GetSalesReportAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(2, report.InvoiceCount);
        Assert.Equal(450_000m, report.TotalSales);
        Assert.Equal(100_000m, report.TotalReturns);
        Assert.Equal(350_000m, report.NetSales);

        var byProductA = Assert.Single(report.ByProduct, x => x.Name == "Product A");
        Assert.Equal(1m, byProductA.Quantity);
        Assert.Equal(80_000m, byProductA.NetAmount);

        var byProductB = Assert.Single(report.ByProduct, x => x.Name == "Product B");
        Assert.Equal(270_000m, byProductB.NetAmount);

        var byCustomer = Assert.Single(report.ByCustomer);
        Assert.Equal(350_000m, byCustomer.NetAmount);
    }

    [Fact]
    public async Task CashFlowReport_SeparatesInflowAndOutflow()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var treasury = new TreasuryService(database);

        var customer = await parties.SaveAsync(new Party
        { Code = "CASH-C", Name = "Cash Customer", Type = PartyType.Customer });
        Assert.True(customer.Success, customer.Error);
        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var expenseId = await AccountIdAsync(database, "5103");

        var receipt = await treasury.CreateManualAsync(new CashTransaction
        {
            Type = CashTransactionType.Receipt, TransactionDate = DateTime.Today,
            PartyId = customer.Value, CashboxId = cashbox.Id, Amount = 300_000m,
            Description = "Cash in"
        });
        Assert.True(receipt.Success, receipt.Error);

        var expense = await treasury.CreateExpenseAsync(
            expenseId, cashbox.Id, null, 100_000m, DateTime.Today, "Cash out");
        Assert.True(expense.Success, expense.Error);

        var report = await accounts.GetCashFlowReportAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(300_000m, report.Inflow);
        Assert.Equal(100_000m, report.Outflow);
        Assert.Equal(200_000m, report.Net);
        Assert.Equal(2, report.Rows.Count);
    }

    [Fact]
    public async Task AttachmentService_CopiesAndDeletesOwnerFiles()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var saved = await parties.SaveAsync(new Party
        { Code = "ATT-P", Name = "Attachment Party", Type = PartyType.Customer });
        Assert.True(saved.Success, saved.Error);

        var root = Path.GetDirectoryName(temp.Path)!;
        var source = Path.Combine(root, "receipt.txt");
        await File.WriteAllTextAsync(source, "test attachment content");

        var previous = Environment.GetEnvironmentVariable("DAKHL_ATTACHMENT_DIR");
        Environment.SetEnvironmentVariable("DAKHL_ATTACHMENT_DIR", Path.Combine(root, "attachments"));
        try
        {
            var service = new AttachmentService(database);
            var added = await service.AddAsync("party", saved.Value, source);
            Assert.True(added.Success, added.Error);

            var list = await service.GetAsync("party", saved.Value);
            var item = Assert.Single(list);
            Assert.Equal("receipt.txt", item.FileName);
            Assert.True(item.SizeBytes > 0);
            Assert.True(File.Exists(item.StoredPath));

            var deleted = await service.DeleteAsync(item.Id);
            Assert.True(deleted.Success, deleted.Error);
            Assert.Empty(await service.GetAsync("party", saved.Value));
            Assert.False(File.Exists(item.StoredPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable("DAKHL_ATTACHMENT_DIR", previous);
        }
    }

    [Fact]
    public async Task YearEndClosing_TransfersProfitToRetainedEarnings()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);
        var journals = new JournalService(database);

        var customer = await parties.SaveAsync(new Party
        { Code = "CLS-C", Name = "Closing Customer", Type = PartyType.Customer });
        Assert.True(customer.Success, customer.Error);

        var revenueId = await AccountIdAsync(database, "4101");
        var expenseId = await AccountIdAsync(database, "5103");
        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());

        var sale = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Sale, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            PaymentType = PaymentType.Credit,
            Lines = { new InvoiceLine { Description = "Service", Quantity = 1, UnitPrice = 1_000_000m, TaxRate = 0, AccountId = revenueId } }
        });
        Assert.True(sale.Success, sale.Error);

        var expense = await treasury.CreateExpenseAsync(expenseId, cashbox.Id, null,
            400_000m, DateTime.Today, "Rent");
        Assert.True(expense.Success, expense.Error);

        var before = await accounts.GetProfitLossAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(1_000_000m, before.Revenue);
        Assert.Equal(400_000m, before.Expenses);

        var closed = await accounts.CloseYearAsync(DateTime.Today);
        Assert.True(closed.Success, closed.Error);

        // Closing entries must not distort the profit-and-loss figures of the period.
        var after = await accounts.GetProfitLossAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(1_000_000m, after.Revenue);
        Assert.Equal(400_000m, after.Expenses);

        var closingEntries = (await journals.GetAllAsync()).Where(x => x.Source == JournalSource.Closing).ToList();
        Assert.Single(closingEntries);

        var repeat = await accounts.CloseYearAsync(DateTime.Today);
        Assert.False(repeat.Success);
    }

    [Fact]
    public async Task FiscalLock_BlocksPostingOnOrBeforeLockedDate_AndPersistsSetting()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();

        var maintenance = new MaintenanceService(database, initializer);
        var lockDate = DateTime.Today;
        await maintenance.SaveSettingsAsync(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["fiscal_lock_date"] = lockDate.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)
        });

        // The allow-list must not silently drop the new setting.
        var settings = await maintenance.GetSettingsAsync();
        Assert.True(settings.ContainsKey("fiscal_lock_date"));

        var journals = new JournalService(database);
        var cash = await AccountIdAsync(database, "1103");
        var revenue = await AccountIdAsync(database, "4101");

        JournalEntry Entry(DateTime date) => new()
        {
            EntryDate = date,
            Description = "Fiscal lock test",
            Lines =
            {
                new JournalLine { AccountId = cash, Debit = 1_000m },
                new JournalLine { AccountId = revenue, Credit = 1_000m }
            }
        };

        var blocked = await journals.CreateAsync(Entry(lockDate));
        Assert.False(blocked.Success);
        Assert.Contains("قفل", blocked.Error);

        var allowed = await journals.CreateAsync(Entry(lockDate.AddDays(1)));
        Assert.True(allowed.Success, allowed.Error);
    }

    [Fact]
    public async Task Startup_BackfillsBankCode_ForKnownLegacyBankName()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        var initializer = new DatabaseInitializer(database, seedDemoData: false);
        await initializer.InitializeAsync();

        var treasury = new TreasuryService(database);
        var saved = await treasury.SaveBankAsync(new BankAccount { Name = "حساب قدیمی", BankName = "بانک ملت" });
        Assert.True(saved.Success, saved.Error);
        var unknown = await treasury.SaveBankAsync(new BankAccount { Name = "بانک محلی", BankName = "بانک محلی ویژه" });
        Assert.True(unknown.Success, unknown.Error);

        // Simulate legacy rows without code.
        await ExecuteAsync(database, "UPDATE banks SET bank_code=NULL;");
        await initializer.InitializeAsync(); // should backfill known names only

        var rows = await treasury.GetBanksAsync();
        Assert.Equal("mellat", rows.Single(x => x.Id == saved.Value).BankCode);
        Assert.Null(rows.Single(x => x.Id == unknown.Value).BankCode);
    }

    [Fact]
    public async Task AuditService_RecordsAndFiltersEntries()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var audit = new AuditService(database);
        await audit.LogAsync("ایجاد", "party", 5, "شخص تست ثبت شد");
        await audit.LogAsync("حذف", "invoice", 7, "فاکتور تست حذف شد");

        var all = await audit.GetAsync();
        Assert.Equal(2, all.Count);

        var filtered = await audit.GetAsync(search: "فاکتور");
        var entry = Assert.Single(filtered);
        Assert.Equal("invoice", entry.EntityType);
        Assert.Equal("حذف", entry.Action);
    }

    [Fact]
    public async Task FixedAssetDepreciation_PostsEntryAndAdvancesBookValue()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var assets = new FixedAssetService(database);
        var journals = new JournalService(database);

        var saved = await assets.SaveAsync(new FixedAsset
        {
            Code = "FA-TEST",
            Name = "Test Equipment",
            PurchaseDate = DateTime.Today.AddMonths(-2),
            Cost = 12_000_000m,
            SalvageValue = 0m,
            UsefulLifeMonths = 12
        });
        Assert.True(saved.Success, saved.Error);

        var run = await assets.RunDepreciationAsync(DateTime.Today);
        Assert.True(run.Success, run.Error);
        Assert.Equal(1_000_000m, run.Value);

        var asset = await assets.GetByIdAsync(saved.Value);
        Assert.NotNull(asset);
        Assert.Equal(1_000_000m, asset!.AccumulatedDepreciation);
        Assert.Equal(11_000_000m, asset.BookValue);

        // A second run in the same Persian month must be rejected.
        var repeat = await assets.RunDepreciationAsync(DateTime.Today);
        Assert.False(repeat.Success);

        var entries = (await journals.GetAllAsync()).Where(x => x.Source == JournalSource.Depreciation).ToList();
        Assert.Single(entries);
    }

    [Fact]
    public async Task Payroll_PostsBalancedEntryAndSupportsDeletion()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var payroll = new PayrollService(database);
        var journals = new JournalService(database);

        var employee = await parties.SaveAsync(new Party
        {
            Code = "EMP-1",
            Name = "Test Employee",
            Type = PartyType.Employee
        });
        Assert.True(employee.Success, employee.Error);

        var saved = await payroll.SaveAsync(new PayrollEntry
        {
            PayDate = DateTime.Today,
            PartyId = employee.Value,
            BaseSalary = 10_000_000m,
            Allowances = 1_000_000m,
            Deductions = 1_000_000m,
            Description = "Monthly payroll"
        });
        Assert.True(saved.Success, saved.Error);

        var entries = await payroll.GetAllAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        var entry = Assert.Single(entries);
        Assert.Equal(11_000_000m, entry.Gross);
        Assert.Equal(10_000_000m, entry.Net);
        Assert.NotNull(entry.JournalEntryId);

        var journal = Assert.Single(await journals.GetAllAsync(),
            x => x.Source == JournalSource.Payroll && x.Id == entry.JournalEntryId);
        Assert.Equal(journal.TotalDebit, journal.TotalCredit);

        var deleted = await payroll.DeleteAsync(entry.Id);
        Assert.True(deleted.Success, deleted.Error);
        Assert.Empty(await payroll.GetAllAsync());
    }

    [Fact]
    public async Task Inventory_PurchaseAndSale_UpdateStockAndPostCogs_AndCancellationRestoresIt()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var products = new ProductService(database);
        var invoices = new InvoiceService(database);
        var accounts = new AccountService(database);
        var inventory = new InventoryService(database);

        var supplier = await parties.SaveAsync(new Party
        { Code = "INV-SUP", Name = "Inventory Supplier", Type = PartyType.Supplier });
        var customer = await parties.SaveAsync(new Party
        { Code = "INV-CUS", Name = "Inventory Customer", Type = PartyType.Customer });
        Assert.True(supplier.Success, supplier.Error);
        Assert.True(customer.Success, customer.Error);

        var product = await products.SaveAsync(new Product
        {
            Code = "INV-P1",
            Name = "Tracked Product",
            SalePrice = 200_000m,
            PurchasePrice = 100_000m,
            TrackInventory = true
        });
        Assert.True(product.Success, product.Error);

        var purchaseAccount = await AccountIdAsync(database, "5102");
        var revenueAccount = await AccountIdAsync(database, "4101");

        var purchase = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Purchase,
            InvoiceDate = DateTime.Today,
            PartyId = supplier.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value,
                    Description = "Tracked Product",
                    Quantity = 10,
                    UnitPrice = 100_000m,
                    TaxRate = 0,
                    AccountId = purchaseAccount
                }
            }
        });
        Assert.True(purchase.Success, purchase.Error);

        var storedProduct = await products.GetByIdAsync(product.Value);
        Assert.Equal(10m, storedProduct!.StockQuantity);
        Assert.Equal(100_000m, storedProduct.AverageCost);
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1104")));

        var sale = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = customer.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value,
                    Description = "Tracked Product",
                    Quantity = 4,
                    UnitPrice = 200_000m,
                    TaxRate = 0,
                    AccountId = revenueAccount
                }
            }
        });
        Assert.True(sale.Success, sale.Error);

        var afterSale = await products.GetByIdAsync(product.Value);
        Assert.Equal(6m, afterSale!.StockQuantity);
        Assert.Equal(100_000m, afterSale.AverageCost);
        Assert.Equal(400_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "5101")));
        Assert.Equal(600_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1104")));
        Assert.Equal(6m, await inventory.GetStockQuantityAsync(product.Value));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));

        var cancelled = await invoices.CancelAsync(sale.Value);
        Assert.True(cancelled.Success, cancelled.Error);

        var afterCancel = await products.GetByIdAsync(product.Value);
        Assert.Equal(10m, afterCancel!.StockQuantity);
        Assert.Equal(0m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "5101")));
        Assert.Equal(1_000_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1104")));
        var remaining = Assert.Single(await inventory.GetMovementsAsync(product.Value));
        Assert.Equal("purchase", remaining.SourceType);

        var afterCancelTrial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(afterCancelTrial.Sum(x => x.Debit), afterCancelTrial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task Inventory_SaleEditAndCountAdjustment_KeepStockAndCogsConsistent()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var products = new ProductService(database);
        var invoices = new InvoiceService(database);
        var accounts = new AccountService(database);
        var inventory = new InventoryService(database);

        var supplier = await parties.SaveAsync(new Party
        { Code = "INV-SUP2", Name = "Supplier 2", Type = PartyType.Supplier });
        var customer = await parties.SaveAsync(new Party
        { Code = "INV-CUS2", Name = "Customer 2", Type = PartyType.Customer });
        Assert.True(supplier.Success, supplier.Error);
        Assert.True(customer.Success, customer.Error);

        var product = await products.SaveAsync(new Product
        {
            Code = "INV-P2",
            Name = "Tracked Product 2",
            SalePrice = 200_000m,
            PurchasePrice = 100_000m,
            TrackInventory = true
        });
        Assert.True(product.Success, product.Error);

        var purchaseAccount = await AccountIdAsync(database, "5102");
        var revenueAccount = await AccountIdAsync(database, "4101");

        var purchase = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Purchase,
            InvoiceDate = DateTime.Today,
            PartyId = supplier.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Tracked Product 2",
                    Quantity = 10, UnitPrice = 100_000m, TaxRate = 0, AccountId = purchaseAccount
                }
            }
        });
        Assert.True(purchase.Success, purchase.Error);

        var sale = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = customer.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Tracked Product 2",
                    Quantity = 4, UnitPrice = 200_000m, TaxRate = 0, AccountId = revenueAccount
                }
            }
        });
        Assert.True(sale.Success, sale.Error);

        var editable = await invoices.GetByIdAsync(sale.Value);
        Assert.NotNull(editable);
        editable!.Lines[0].Quantity = 2;
        var updated = await invoices.UpdateAsync(editable);
        Assert.True(updated.Success, updated.Error);

        var afterEdit = await products.GetByIdAsync(product.Value);
        Assert.Equal(8m, afterEdit!.StockQuantity);
        Assert.Equal(200_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "5101")));
        Assert.Equal(800_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1104")));

        var adjusted = await inventory.AdjustAsync(product.Value, 6m, DateTime.Today, "شمارش دوره‌ای");
        Assert.True(adjusted.Success, adjusted.Error);

        var afterAdjustment = await products.GetByIdAsync(product.Value);
        Assert.Equal(6m, afterAdjustment!.StockQuantity);
        Assert.Equal(400_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "5101")));
        Assert.Equal(600_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1104")));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task Inventory_SaleAndPurchaseReturns_RestoreStockAndCogs()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var products = new ProductService(database);
        var invoices = new InvoiceService(database);
        var accounts = new AccountService(database);

        var supplier = await parties.SaveAsync(new Party
        { Code = "RET-SUP", Name = "Return Supplier", Type = PartyType.Supplier });
        var customer = await parties.SaveAsync(new Party
        { Code = "RET-CUS", Name = "Return Customer", Type = PartyType.Customer });
        Assert.True(supplier.Success, supplier.Error);
        Assert.True(customer.Success, customer.Error);

        var product = await products.SaveAsync(new Product
        {
            Code = "RET-P1", Name = "Return Product",
            SalePrice = 200_000m, PurchasePrice = 100_000m, TrackInventory = true
        });
        Assert.True(product.Success, product.Error);

        var purchaseAccount = await AccountIdAsync(database, "5102");
        var revenueAccount = await AccountIdAsync(database, "4101");

        var purchase = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Purchase, InvoiceDate = DateTime.Today, PartyId = supplier.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Return Product",
                    Quantity = 10, UnitPrice = 100_000m, TaxRate = 0, AccountId = purchaseAccount
                }
            }
        });
        Assert.True(purchase.Success, purchase.Error);

        var sale = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Sale, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Return Product",
                    Quantity = 4, UnitPrice = 200_000m, TaxRate = 0, AccountId = revenueAccount
                }
            }
        });
        Assert.True(sale.Success, sale.Error);

        var saleReturn = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.SaleReturn, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Return Product",
                    Quantity = 2, UnitPrice = 200_000m, TaxRate = 0, AccountId = revenueAccount
                }
            }
        });
        Assert.True(saleReturn.Success, saleReturn.Error);

        var purchaseReturn = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.PurchaseReturn, InvoiceDate = DateTime.Today, PartyId = supplier.Value,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Return Product",
                    Quantity = 1, UnitPrice = 100_000m, TaxRate = 0, AccountId = purchaseAccount
                }
            }
        });
        Assert.True(purchaseReturn.Success, purchaseReturn.Error);

        var stored = await products.GetByIdAsync(product.Value);
        Assert.Equal(7m, stored!.StockQuantity);
        Assert.Equal(100_000m, stored.AverageCost);
        Assert.Equal(200_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "5101")));
        Assert.Equal(700_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1104")));

        var trial = await accounts.GetTrialBalanceAsync();
        Assert.Equal(trial.Sum(x => x.Debit), trial.Sum(x => x.Credit));
    }

    [Fact]
    public async Task CreditLimit_BlocksCreditSalesAboveLimit_ButAllowsCashAndInLimitSales()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var invoices = new InvoiceService(database);
        var treasury = new TreasuryService(database);
        var revenueId = await AccountIdAsync(database, "4101");

        var saved = await parties.SaveAsync(new Party
        {
            Code = "LIMIT-CUSTOMER",
            Name = "Credit Limit Customer",
            Type = PartyType.Customer,
            CreditLimit = 1_000_000m
        });
        Assert.True(saved.Success, saved.Error);

        Invoice CreditInvoice(decimal price) => new()
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Service", Quantity = 1, UnitPrice = price,
                    TaxRate = 0, AccountId = revenueId
                }
            }
        };

        var blocked = await invoices.CreateAsync(CreditInvoice(1_200_000m));
        Assert.False(blocked.Success);
        Assert.Contains("سقف اعتبار", blocked.Error);
        Assert.Empty(await invoices.GetAllAsync());
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(database, "SELECT COUNT(*) FROM invoices WHERE id<>$id", -1)));

        var allowed = await invoices.CreateAsync(CreditInvoice(800_000m));
        Assert.True(allowed.Success, allowed.Error);

        var overLimit = await invoices.CreateAsync(CreditInvoice(500_000m));
        Assert.False(overLimit.Success);
        Assert.Contains("سقف اعتبار", overLimit.Error);

        var cashbox = Assert.Single(await treasury.GetCashboxesAsync());
        var cashInvoice = CreditInvoice(2_000_000m);
        cashInvoice.PaymentType = PaymentType.Cash;
        cashInvoice.CashboxId = cashbox.Id;
        var cashResult = await invoices.CreateAsync(cashInvoice);
        Assert.True(cashResult.Success, cashResult.Error);

        var stored = await parties.GetByIdAsync(saved.Value);
        Assert.Equal(800_000m, stored!.Receivable);
    }

    [Fact]
    public async Task SayadId_IsStored_ForManualAndInvoiceCheques()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var cheques = new ChequeService(database);
        var invoices = new InvoiceService(database);
        var revenueId = await AccountIdAsync(database, "4101");

        var saved = await parties.SaveAsync(new Party
        {
            Code = "SAYAD-CUSTOMER", Name = "Sayad Customer", Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var manual = await cheques.SaveManualAsync(new Cheque
        {
            Number = "123456", SayadId = "123456789012345678901234",
            Direction = ChequeDirection.Received, PartyId = saved.Value,
            BankName = "Test Bank", Amount = 250_000m,
            IssueDate = DateTime.Today, DueDate = DateTime.Today.AddMonths(1)
        });
        Assert.True(manual.Success, manual.Error);
        var storedCheque = Assert.Single(await cheques.GetAllAsync(), x => x.Id == manual.Value);
        Assert.Equal("123456789012345678901234", storedCheque.SayadId);
        Assert.Single(await cheques.GetAllAsync(search: "123456789012345678901234"));

        var invoice = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Cheque,
            ChequePayments =
            {
                new InvoiceChequePayment
                {
                    Number = "INV-CHQ", Serial = "SER-1", SayadId = "99887766554433221100",
                    BankName = "Test Bank", Amount = 100_000m, DueDate = DateTime.Today.AddDays(10)
                }
            },
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Service", Quantity = 1, UnitPrice = 100_000m,
                    TaxRate = 0, AccountId = revenueId
                }
            }
        };
        var created = await invoices.CreateAsync(invoice);
        Assert.True(created.Success, created.Error);
        var storedInvoice = await invoices.GetByIdAsync(invoice.Id);
        var payment = Assert.Single(storedInvoice!.ChequePayments);
        Assert.Equal("99887766554433221100", payment.SayadId);
    }

    [Fact]
    public async Task RecurringInvoice_GeneratesDueInvoices_AndAdvancesNextDate()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var invoices = new InvoiceService(database);
        var revenueId = await AccountIdAsync(database, "4101");
        var saved = await parties.SaveAsync(new Party
        {
            Code = "RECUR-CUSTOMER", Name = "Recurring Customer", Type = PartyType.Customer
        });
        Assert.True(saved.Success, saved.Error);

        var source = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = DateTime.Today,
            PartyId = saved.Value,
            PaymentType = PaymentType.Credit,
            Description = "Monthly retainer",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "Monthly support", Quantity = 1, UnitPrice = 300_000m,
                    TaxRate = 0, AccountId = revenueId
                }
            }
        };
        var created = await invoices.CreateAsync(source);
        Assert.True(created.Success, created.Error);

        var recurring = new RecurringInvoiceService(database, invoices);
        var templateResult = await recurring.CreateFromInvoiceAsync(source.Id, 1, DateTime.Today);
        Assert.True(templateResult.Success, templateResult.Error);

        var firstRun = await recurring.RunDueAsync(DateTime.Today);
        Assert.True(firstRun.Success, firstRun.Error);
        Assert.Equal(1, firstRun.Value);

        var sales = await invoices.GetAllAsync(InvoiceType.Sale);
        Assert.Equal(2, sales.Count);
        var generated = sales.Single(x => x.Id != source.Id);
        Assert.Equal(300_000m, generated.Total);
        Assert.Equal(PaymentType.Credit, generated.PaymentType);
        Assert.Equal("Monthly retainer", generated.Description);

        var template = await recurring.GetByIdAsync(templateResult.Value);
        Assert.Equal(PersianDateUtil.AddMonths(DateTime.Today, 1).Date, template!.NextDate.Date);
        Assert.NotNull(template.LastGeneratedAt);

        var sameDay = await recurring.RunDueAsync(DateTime.Today);
        Assert.Equal(0, sameDay.Value);
        var invoicesAfter = await invoices.GetAllAsync(InvoiceType.Sale);
        Assert.Equal(2, invoicesAfter.Count);

        var nextRun = await recurring.RunDueAsync(PersianDateUtil.AddMonths(DateTime.Today, 1));
        Assert.Equal(1, nextRun.Value);
        Assert.Equal(3, (await invoices.GetAllAsync(InvoiceType.Sale)).Count);
    }

    [Fact]
    public async Task BankStatementImport_ReconcilesMatchingTransaction_AndLeavesUnmatchedLines()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var treasury = new TreasuryService(database);
        var parties = new PartyService(database);
        var bank = await treasury.SaveBankAsync(new BankAccount { Name = "Main", BankName = "Test Bank" });
        Assert.True(bank.Success, bank.Error);
        var party = await parties.SaveAsync(new Party
        {
            Code = "BANK-CUSTOMER", Name = "Bank Customer", Type = PartyType.Customer
        });
        Assert.True(party.Success, party.Error);

        var receipt = await treasury.CreateManualAsync(new CashTransaction
        {
            Type = CashTransactionType.Receipt,
            Method = PaymentMethod.Bank,
            PartyId = party.Value,
            BankAccountId = bank.Value,
            Amount = 450_000m,
            TransactionDate = DateTime.Today,
            Description = "حساب مشتری"
        });
        Assert.True(receipt.Success, receipt.Error);

        var result = await treasury.ImportStatementAsync(bank.Value, new[]
        {
            new BankStatementLine { Date = DateTime.Today, Amount = 450_000m, Description = "واریز مشتری" },
            new BankStatementLine { Date = DateTime.Today.AddDays(-1), Amount = 999_000m, Description = "نامشخص" }
        });
        Assert.True(result.Success, result.Error);
        Assert.Equal(2, result.Value!.TotalLines);
        Assert.Equal(1, result.Value.MatchedCount);
        Assert.Equal(1, result.Value.UnmatchedCount);
        Assert.Contains(receipt.Value, result.Value.MatchedTransactionIds);

        var stored = Assert.Single(await treasury.GetTransactionsAsync(), x => x.Id == receipt.Value);
        Assert.True(stored.IsReconciled);
        Assert.NotNull(stored.ReconciledAt);
    }

    [Fact]
    public async Task Proforma_CreatesNoLedgerOrStock_AndConvertsToPostedCreditInvoice()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var accounts = new AccountService(database);
        var invoices = new InvoiceService(database);
        var products = new ProductService(database);
        var revenueId = await AccountIdAsync(database, "4101");
        var salesAccount = revenueId;

        var customer = await parties.SaveAsync(new Party
        {
            Code = "PRO-CUSTOMER", Name = "Proforma Customer", Type = PartyType.Customer
        });
        Assert.True(customer.Success, customer.Error);
        var product = await products.SaveAsync(new Product
        {
            Code = "PRO-P1", Name = "Tracked Product", Unit = "عدد",
            SalePrice = 500_000m, PurchasePrice = 300_000m, TaxRate = 0,
            IsService = false, TrackInventory = true, SalesAccountId = salesAccount
        });
        Assert.True(product.Success, product.Error);

        var proforma = new Invoice
        {
            Type = InvoiceType.Sale,
            Status = InvoiceStatus.Proforma,
            InvoiceDate = DateTime.Today,
            PartyId = customer.Value,
            Description = "Offer for customer",
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Tracked Product",
                    Quantity = 1, UnitPrice = 500_000m, TaxRate = 0, AccountId = salesAccount
                }
            }
        };
        var created = await invoices.CreateAsync(proforma);
        Assert.True(created.Success, created.Error);

        var stored = await invoices.GetByIdAsync(proforma.Id);
        Assert.NotNull(stored);
        Assert.Equal(InvoiceStatus.Proforma, stored!.Status);
        Assert.Null(stored.JournalEntryId);
        Assert.StartsWith("PRO-", stored.Number);
        Assert.Equal(0m, await accounts.GetBalanceAsync(revenueId));
        Assert.Equal(0m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1103")));

        var stock = await products.GetByIdAsync(product.Value);
        Assert.Equal(0m, stock!.StockQuantity);
        Assert.Equal(0L, Convert.ToInt64(await ScalarAsync(database, "SELECT COUNT(*) FROM journal_entries WHERE id<>$id", -1)));

        var converted = await invoices.ConvertProformaAsync(proforma.Id);
        Assert.True(converted.Success, converted.Error);

        var finalInvoice = await invoices.GetByIdAsync(converted.Value);
        Assert.NotNull(finalInvoice);
        Assert.Equal(InvoiceStatus.Posted, finalInvoice!.Status);
        Assert.Equal(PaymentType.Credit, finalInvoice.PaymentType);
        Assert.Equal(500_000m, finalInvoice.Total);
        Assert.Equal(0m, finalInvoice.PaidAmount);
        Assert.NotNull(finalInvoice.JournalEntryId);
        Assert.Equal(500_000m, await accounts.GetBalanceAsync(await AccountIdAsync(database, "1103")));
        Assert.Equal(-500_000m, await accounts.GetBalanceAsync(revenueId));

        var old = await invoices.GetByIdAsync(proforma.Id);
        Assert.Equal(InvoiceStatus.Converted, old!.Status);
        Assert.Equal(finalInvoice.Id, old.ConvertedInvoiceId);

        var again = await invoices.ConvertProformaAsync(proforma.Id);
        Assert.False(again.Success);
    }

    [Fact]
    public async Task UserService_SeedsAdmin_ManagesRoles_AndVerifiesPins()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var users = new UserService(database);
        var admin = await users.EnsureDefaultAdminAsync();
        Assert.Equal("admin", admin.Username);
        Assert.Equal(UserRole.Admin, admin.Role);
        Assert.False(admin.HasPin);

        var accountant = await users.SaveAsync(new AppUser
        {
            Username = "accountant", DisplayName = "حسابدار اصلی", Role = UserRole.Accountant, IsActive = true
        }, "1234");
        Assert.True(accountant.Success, accountant.Error);

        var wrongPin = await users.AuthenticateAsync(accountant.Value, "0000");
        Assert.False(wrongPin.Success);
        var rightPin = await users.AuthenticateAsync(accountant.Value, "1234");
        Assert.True(rightPin.Success, rightPin.Error);
        Assert.Equal(UserRole.Accountant, rightPin.Value!.Role);

        var viewer = await users.SaveAsync(new AppUser
        {
            Username = "viewer", DisplayName = "ناظر", Role = UserRole.Viewer, IsActive = true
        });
        Assert.True(viewer.Success, viewer.Error);
        var noPinLogin = await users.AuthenticateAsync(viewer.Value, null);
        Assert.True(noPinLogin.Success, noPinLogin.Error);

        var duplicate = await users.SaveAsync(new AppUser
        {
            Username = "ACCOUNTANT", DisplayName = "تکراری", Role = UserRole.Seller, IsActive = true
        });
        Assert.False(duplicate.Success);

        var deleteLastAdmin = await users.DeleteAsync(admin.Id);
        Assert.False(deleteLastAdmin.Success);
        Assert.Contains("مدیر فعال", deleteLastAdmin.Error);

        var deactivateLastAdmin = await users.SetActiveAsync(admin.Id, false);
        Assert.False(deactivateLastAdmin.Success);

        var demoteLastAdmin = await users.SaveAsync(new AppUser
        {
            Id = admin.Id, Username = admin.Username, DisplayName = admin.DisplayName,
            Role = UserRole.Accountant, IsActive = true
        });
        Assert.False(demoteLastAdmin.Success);

        var changedPin = await users.SetPinAsync(accountant.Value, "5678");
        Assert.True(changedPin.Success, changedPin.Error);
        Assert.False((await users.AuthenticateAsync(accountant.Value, "1234")).Success);
        Assert.True((await users.AuthenticateAsync(accountant.Value, "5678")).Success);

        Assert.Contains("ManageUsers", RolePermissions.For(UserRole.Admin).ToString());
        Assert.True((RolePermissions.For(UserRole.Admin) & Permission.BackupRestore) == Permission.BackupRestore);
        Assert.False((RolePermissions.For(UserRole.Accountant) & Permission.ManageUsers) == Permission.ManageUsers);
        Assert.False((RolePermissions.For(UserRole.Seller) & Permission.ManageTreasury) == Permission.ManageTreasury);
        var viewerPermissions = RolePermissions.For(UserRole.Viewer);
        Assert.True((viewerPermissions & Permission.View) == Permission.View);
        Assert.False((viewerPermissions & Permission.ManageInvoices) == Permission.ManageInvoices);
    }

    [Fact]
    public async Task InvoiceProfitReport_ComputesRevenueAndCogsPerInvoice_WithReturns()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();

        var parties = new PartyService(database);
        var products = new ProductService(database);
        var invoices = new InvoiceService(database);
        var accounts = new AccountService(database);

        var supplier = await parties.SaveAsync(new Party
        { Code = "PROF-SUP", Name = "Profit Supplier", Type = PartyType.Supplier });
        var customer = await parties.SaveAsync(new Party
        { Code = "PROF-CUS", Name = "Profit Customer", Type = PartyType.Customer });
        Assert.True(supplier.Success, supplier.Error);
        Assert.True(customer.Success, customer.Error);

        var product = await products.SaveAsync(new Product
        {
            Code = "PROF-P1", Name = "Profit Product", SalePrice = 200_000m,
            PurchasePrice = 100_000m, TrackInventory = true
        });
        Assert.True(product.Success, product.Error);
        var purchaseAccount = await AccountIdAsync(database, "5102");
        var revenueAccount = await AccountIdAsync(database, "4101");

        var purchase = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Purchase, InvoiceDate = DateTime.Today, PartyId = supplier.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Buy", Quantity = 10,
                    UnitPrice = 100_000m, TaxRate = 0, AccountId = purchaseAccount
                }
            }
        });
        Assert.True(purchase.Success, purchase.Error);

        var sale = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.Sale, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            PaymentType = PaymentType.Credit,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Sell", Quantity = 2,
                    UnitPrice = 200_000m, TaxRate = 0, AccountId = revenueAccount
                }
            }
        });
        Assert.True(sale.Success, sale.Error);

        var saleReturn = await invoices.CreateAsync(new Invoice
        {
            Type = InvoiceType.SaleReturn, InvoiceDate = DateTime.Today, PartyId = customer.Value,
            Lines =
            {
                new InvoiceLine
                {
                    ProductId = product.Value, Description = "Return", Quantity = 1,
                    UnitPrice = 200_000m, TaxRate = 0, AccountId = revenueAccount
                }
            }
        });
        Assert.True(saleReturn.Success, saleReturn.Error);

        var report = await accounts.GetInvoiceProfitReportAsync(DateTime.Today.AddDays(-1), DateTime.Today.AddDays(1));
        Assert.Equal(2, report.Rows.Count);

        var saleRow = Assert.Single(report.Rows, x => x.InvoiceId == sale.Value);
        Assert.Equal(400_000m, saleRow.Revenue);
        Assert.Equal(200_000m, saleRow.Cogs);
        Assert.Equal(200_000m, saleRow.GrossProfit);
        Assert.Equal(50m, saleRow.MarginPercent);

        var returnRow = Assert.Single(report.Rows, x => x.InvoiceId == saleReturn.Value);
        Assert.Equal(-200_000m, returnRow.Revenue);
        Assert.Equal(-100_000m, returnRow.Cogs);
        Assert.Equal(-100_000m, returnRow.GrossProfit);
        Assert.Equal("برگشت از فروش", returnRow.TypeName);

        Assert.Equal(200_000m, report.TotalRevenue);
        Assert.Equal(100_000m, report.TotalCogs);
        Assert.Equal(100_000m, report.TotalProfit);
    }

    private static async Task<long> PartyLineCountAsync(SqliteDatabase database, string entryNumber, string accountCode)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = """
            SELECT COUNT(*)
            FROM journal_lines l JOIN journal_entries e ON e.id=l.entry_id
            WHERE e.number=$number AND l.party_id IS NOT NULL
              AND l.account_id=(SELECT id FROM accounts WHERE code=$code);
            """;
        cmd.Parameters.AddWithValue("$number", entryNumber);
        cmd.Parameters.AddWithValue("$code", accountCode);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }

    private static async Task<int> AccountIdAsync(SqliteDatabase database, string code)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT id FROM accounts WHERE code=$code";
        cmd.Parameters.AddWithValue("$code", code);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task<object?> ScalarAsync(SqliteDatabase database, string sql, int id)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("$id", id);
        return await cmd.ExecuteScalarAsync();
    }

    private static async Task<HashSet<string>> IndexNamesAsync(SqliteDatabase database)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT name FROM sqlite_master WHERE type='index' AND name LIKE 'ix_%';";
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        await using var reader = await cmd.ExecuteReaderAsync();
        while (await reader.ReadAsync()) names.Add(reader.GetString(0));
        return names;
    }

    private static async Task ExecuteAsync(SqliteDatabase database, string sql)
    {
        await using var connection = await database.OpenAsync();
        var cmd = connection.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private sealed class TempDatabase : IDisposable
    {
        private readonly string _folder;
        public string Path { get; }

        public TempDatabase()
        {
            _folder = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dakhl-tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
            Path = System.IO.Path.Combine(_folder, "dakhl.db");
        }

        public void Dispose()
        {
            SqliteConnection.ClearAllPools();
            try { Directory.Delete(_folder, true); } catch { }
        }
    }
}
