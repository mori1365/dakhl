using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class DemoDataSeeder
{
    private readonly SqliteDatabase _database;
    private readonly IInvoiceService _invoices;
    private readonly ITreasuryService _treasury;
    private readonly IPartyService _parties;
    private readonly IInstallmentService _installments;

    public DemoDataSeeder(SqliteDatabase database, IInvoiceService invoices, ITreasuryService treasury,
        IPartyService parties, IInstallmentService installments)
    {
        _database = database;
        _invoices = invoices;
        _treasury = treasury;
        _parties = parties;
        _installments = installments;
    }

    public async Task SeedAsync()
    {
        await using var c = await _database.OpenAsync();
        var check = c.CreateCommand();
        check.CommandText = "SELECT value FROM app_settings WHERE key='demo_seeded'";
        if (await check.ExecuteScalarAsync() is not null) return;

        var parties = await _parties.GetAllAsync();
        var banks = await _treasury.GetBanksAsync();
        var cashboxes = await _treasury.GetCashboxesAsync();
        if (parties.Count < 4 || banks.Count == 0 || cashboxes.Count == 0) return;

        var customer = parties.First(x => x.Name.Contains("آرمان"));
        var parsa = parties.First(x => x.Name.Contains("پارس"));
        var supplier = parties.First(x => x.Type == PartyType.Supplier);
        var sara = parties.First(x => x.Name.Contains("سارا"));
        var today = DateTime.Today;

        var cashSale = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = today.AddDays(-4),
            PartyId = customer.Id,
            PaymentType = PaymentType.Cash,
            BankAccountId = banks[0].Id,
            Description = "فروش و نصب سیستم حسابداری",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "مشاوره و راه‌اندازی سامانه حسابداری",
                    Quantity = 1,
                    UnitPrice = 18_000_000m,
                    TaxRate = 10,
                    AccountId = 0
                }
            }
        };
        await FillLineAccountAsync(cashSale, "4101");
        await _invoices.CreateAsync(cashSale);

        var chequeSale = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = today.AddDays(-1),
            PartyId = parsa.Id,
            PaymentType = PaymentType.Cheque,
            ChequeNumber = "458721",
            ChequeSerial = "۱۲۴۵۸۷",
            ChequeBankName = "بانک صادرات",
            ChequeAccountNumber = "0102030405",
            ChequeDueDate = today.AddDays(16),
            DepositBankAccountId = banks[0].Id,
            Description = "فروش تجهیزات شبکه",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "فروش تجهیزات شبکه و سرور",
                    Quantity = 1,
                    UnitPrice = 40_000_000m,
                    TaxRate = 10,
                    AccountId = 0
                }
            }
        };
        await FillLineAccountAsync(chequeSale, "4101");
        await _invoices.CreateAsync(chequeSale);

        var installmentSale = new Invoice
        {
            Type = InvoiceType.Sale,
            InvoiceDate = today.AddDays(-8),
            PartyId = sara.Id,
            PaymentType = PaymentType.Installment,
            InstallmentCount = 3,
            FirstInstallmentDate = PersianDateUtil.AddMonths(today, 1),
            DownPayment = 6_000_000m,
            DownPaymentCashboxId = cashboxes[0].Id,
            Description = "فروش سرویس پشتیبانی سالانه",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "سرویس پشتیبانی و نگهداری سالانه",
                    Quantity = 1,
                    UnitPrice = 45_000_000m,
                    TaxRate = 0,
                    AccountId = 0
                }
            }
        };
        await FillLineAccountAsync(installmentSale, "4103");
        await _invoices.CreateAsync(installmentSale);

        var purchase = new Invoice
        {
            Type = InvoiceType.Purchase,
            InvoiceDate = today.AddDays(-2),
            PartyId = supplier.Id,
            PaymentType = PaymentType.Cheque,
            ChequeNumber = "771245",
            ChequeSerial = "۰۰۹۸۷۷",
            ChequeBankName = "بانک ملت",
            ChequeDueDate = today.AddDays(8),
            BankAccountId = banks[0].Id,
            Description = "خرید تجهیزات اداری",
            Lines =
            {
                new InvoiceLine
                {
                    Description = "خرید تجهیزات و ملزومات شبکه",
                    Quantity = 1,
                    UnitPrice = 22_000_000m,
                    TaxRate = 10,
                    AccountId = 0
                }
            }
        };
        await FillLineAccountAsync(purchase, "5101");
        await _invoices.CreateAsync(purchase);

        await _treasury.CreateExpenseAsync(await AccountIdAsync("5103"), null, banks[0].Id,
            7_500_000m, today.AddDays(-3), "پرداخت اجاره دفتر مرکزی — ماه جاری");
        await _treasury.CreateExpenseAsync(await AccountIdAsync("5107"), cashboxes[1].Id, null,
            1_200_000m, today.AddDays(-5), "خرید ملزومات اداری");

        await SetSettingAsync(c, "demo_seeded", "1");
    }

    private async Task FillLineAccountAsync(Invoice invoice, string accountCode)
    {
        var id = await AccountIdAsync(accountCode);
        foreach (var line in invoice.Lines) line.AccountId = id;
    }

    private async Task<int> AccountIdAsync(string code)
    {
        await using var c = await _database.OpenAsync();
        var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT id FROM accounts WHERE code=$code";
        cmd.Parameters.AddWithValue("$code", code);
        return Convert.ToInt32(await cmd.ExecuteScalarAsync());
    }

    private static async Task SetSettingAsync(SqliteConnection c, string key, string value)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = "INSERT INTO app_settings(key,value) VALUES($k,$v) ON CONFLICT(key) DO UPDATE SET value=excluded.value";
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", value);
        await cmd.ExecuteNonQueryAsync();
    }
}
