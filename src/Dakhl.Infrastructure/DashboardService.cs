using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class DashboardService : IDashboardService
{
    private readonly SqliteDatabase _database;
    private readonly ITreasuryService _treasury;

    public DashboardService(SqliteDatabase database, ITreasuryService treasury)
    {
        _database = database;
        _treasury = treasury;
    }

    public async Task<DashboardData> GetAsync()
    {
        await using var c = await _database.OpenAsync();
        var balances = await _treasury.GetBalancesAsync();
        var today = DateTime.Today;
        var monthStart = PersianDateUtil.StartOfMonth(today);
        var monthEnd = PersianDateUtil.EndOfMonth(today);

        var data = new DashboardData
        {
            CashBalance = balances.CashTotal,
            BankBalance = balances.BankTotal
        };

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT
                  COALESCE((SELECT SUM(total) FROM invoices WHERE invoice_type=1 AND status=1 AND date(invoice_date)=date($today)),0) AS today_sales,
                  COALESCE((SELECT SUM(total) FROM invoices WHERE invoice_type=1 AND status=1 AND date(invoice_date) BETWEEN date($start) AND date($end)),0) AS month_sales,
                  COALESCE((SELECT SUM(l.debit-l.credit) FROM journal_lines l JOIN journal_entries e ON e.id=l.entry_id
                            JOIN accounts a ON a.id=l.account_id WHERE a.code='1103' AND e.status IN (1,2)),0) AS receivable,
                  COALESCE((SELECT SUM(l.credit-l.debit) FROM journal_lines l JOIN journal_entries e ON e.id=l.entry_id
                            JOIN accounts a ON a.id=l.account_id WHERE a.code='2101' AND e.status IN (1,2)),0) AS payable,
                  COALESCE((SELECT SUM(l.debit-l.credit) FROM journal_lines l JOIN journal_entries e ON e.id=l.entry_id
                            JOIN accounts a ON a.id=l.account_id WHERE a.type=5 AND e.status IN (1,2)
                            AND date(e.entry_date) BETWEEN date($start) AND date($end)),0) AS month_expenses,
                  COALESCE((SELECT COUNT(*) FROM cheques WHERE status=1),0) AS pending_cheques,
                  COALESCE((SELECT SUM(amount) FROM cheques WHERE status=1),0) AS pending_cheque_amount,
                  COALESCE((SELECT COUNT(*) FROM installments WHERE status IN (1,2,4) AND date(due_date)<date($today)),0) AS overdue_installments,
                  COALESCE((SELECT SUM(amount-paid_amount) FROM installments WHERE status IN (1,2,4) AND date(due_date)<date($today)),0) AS overdue_installment_amount,
                  COALESCE((SELECT COUNT(*) FROM invoices WHERE status=1 AND total-paid_amount>0),0) AS open_invoices;
                """;
            cmd.Parameters.AddWithValue("$today", SqliteRead.IsoDate(today));
            cmd.Parameters.AddWithValue("$start", SqliteRead.IsoDate(monthStart));
            cmd.Parameters.AddWithValue("$end", SqliteRead.IsoDate(monthEnd));
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            data.TodaySales = SqliteRead.Money(r, "today_sales");
            data.MonthSales = SqliteRead.Money(r, "month_sales");
            data.TotalReceivable = SqliteRead.Money(r, "receivable");
            data.TotalPayable = SqliteRead.Money(r, "payable");
            data.MonthExpenses = SqliteRead.Money(r, "month_expenses");
            data.PendingChequesCount = SqliteRead.Int(r, "pending_cheques");
            data.PendingChequesAmount = SqliteRead.Money(r, "pending_cheque_amount");
            data.OverdueInstallmentsCount = SqliteRead.Int(r, "overdue_installments");
            data.OverdueInstallmentsAmount = SqliteRead.Money(r, "overdue_installment_amount");
            data.OpenInvoiceCount = SqliteRead.Int(r, "open_invoices");
        }

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT i.*, p.name AS party_name FROM invoices i JOIN parties p ON p.id=i.party_id
                ORDER BY i.invoice_date DESC, i.id DESC LIMIT 6;
                """;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) data.RecentInvoices.Add(Mappers.Invoice(r));
        }

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT ch.*, p.name AS party_name, i.number AS invoice_number
                FROM cheques ch LEFT JOIN parties p ON p.id=ch.party_id
                LEFT JOIN invoices i ON i.id=ch.invoice_id
                WHERE ch.status=1 ORDER BY ch.due_date LIMIT 5;
                """;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) data.UpcomingCheques.Add(Mappers.Cheque(r));
        }

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT ins.*, pl.number AS plan_number, p.name AS party_name
                FROM installments ins JOIN installment_plans pl ON pl.id=ins.plan_id
                JOIN parties p ON p.id=pl.party_id
                WHERE ins.status IN (1,2,5) ORDER BY ins.due_date LIMIT 6;
                """;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) data.UpcomingInstallments.Add(Mappers.Installment(r));
        }

        await using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = """
                SELECT t.*, p.name AS party_name, i.number AS invoice_number, cb.name AS cashbox_name,
                       CASE WHEN b.id IS NULL THEN '' ELSE b.bank_name || ' — ' || b.name END AS bank_display
                FROM cash_transactions t
                LEFT JOIN parties p ON p.id=t.party_id
                LEFT JOIN invoices i ON i.id=t.invoice_id
                LEFT JOIN cashboxes cb ON cb.id=t.cashbox_id
                LEFT JOIN banks b ON b.id=t.bank_id
                ORDER BY t.tx_date DESC, t.id DESC LIMIT 6;
                """;
            await using var r = await cmd.ExecuteReaderAsync();
            while (await r.ReadAsync()) data.RecentTransactions.Add(Mappers.CashTransaction(r));
        }

        var sales = new decimal[6];
        var purchases = new decimal[6];
        var labels = new string[6];
        for (var i = 5; i >= 0; i--)
        {
            var start = PersianDateUtil.AddMonths(monthStart, -i);
            var end = PersianDateUtil.EndOfMonth(start);
            labels[5 - i] = MonthName(PersianDateUtil.Month(start));
            await using var cmd = c.CreateCommand();
            cmd.CommandText = """
                SELECT COALESCE(SUM(CASE WHEN invoice_type=1 THEN total ELSE 0 END),0) AS sales,
                       COALESCE(SUM(CASE WHEN invoice_type=2 THEN total ELSE 0 END),0) AS purchases
                FROM invoices WHERE status=1 AND date(invoice_date) BETWEEN date($start) AND date($end);
                """;
            cmd.Parameters.AddWithValue("$start", SqliteRead.IsoDate(start));
            cmd.Parameters.AddWithValue("$end", SqliteRead.IsoDate(end));
            await using var r = await cmd.ExecuteReaderAsync();
            await r.ReadAsync();
            sales[5 - i] = SqliteRead.Money(r, "sales");
            purchases[5 - i] = SqliteRead.Money(r, "purchases");
        }
        for (var i = 0; i < 6; i++)
            data.MonthlySales.Add(new MonthlyPoint { Label = labels[i], Sales = sales[i], Purchases = purchases[i] });

        data.AccountBalances.Add(new AccountBalanceSummary { Name = "نقد و بانک", Balance = balances.Total });
        data.AccountBalances.Add(new AccountBalanceSummary { Name = "مطالبات", Balance = data.TotalReceivable });
        data.AccountBalances.Add(new AccountBalanceSummary { Name = "بدهی‌ها", Balance = data.TotalPayable });
        var inventory = await ScalarAsync(c, "SELECT COALESCE(SUM(l.debit-l.credit),0) FROM journal_lines l JOIN journal_entries e ON e.id=l.entry_id JOIN accounts a ON a.id=l.account_id WHERE a.code='1104' AND e.status IN (1,2)");
        data.AccountBalances.Add(new AccountBalanceSummary { Name = "موجودی کالا", Balance = inventory });
        var max = data.AccountBalances.Max(x => Math.Abs(x.Balance));
        foreach (var item in data.AccountBalances)
            item.Share = max == 0 ? 0 : Math.Round(Math.Abs(item.Balance) / Math.Abs(max) * 100, 1);

        return data;
    }

    private static async Task<decimal> ScalarAsync(SqliteConnection c, string sql)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return Money.FromScalar(await cmd.ExecuteScalarAsync());
    }

    private static string MonthName(int month) => month switch
    {
        1 => "فروردین", 2 => "اردیبهشت", 3 => "خرداد", 4 => "تیر",
        5 => "مرداد", 6 => "شهریور", 7 => "مهر", 8 => "آبان",
        9 => "آذر", 10 => "دی", 11 => "بهمن", 12 => "اسفند", _ => ""
    };
}
