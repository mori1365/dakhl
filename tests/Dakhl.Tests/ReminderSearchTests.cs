using Dakhl.Infrastructure;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Dakhl.Tests;

public sealed class ReminderSearchTests
{
    [Fact]
    public async Task Search_FindsMatchingRecords_AndEscapesWildcards()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();
        await using (var c = await database.OpenAsync())
        {
            await ExecuteAsync(c, """
                INSERT INTO parties(code, name, type, created_at) VALUES('P-1', 'شرکت آلفا', 1, '2026-01-01');
                INSERT INTO parties(code, name, type, created_at) VALUES('P-2', 'فروشگاه بتا', 2, '2026-01-01');
                INSERT INTO products(code, name, category, sale_price, created_at)
                    VALUES('K-10', 'لپ‌تاپ حرفه‌ای', 'رایانه', 50000000, '2026-01-01');
                INSERT INTO cheques(number, serial, direction, status, party_id, bank_name, amount,
                                    issue_date, due_date, created_at)
                    VALUES('CH-900', 'سری-۱', 1, 1, 1, 'بانک ملت', 12000000,
                           '2026-01-01', '2026-02-01', '2026-01-01');
                """);
        }

        var search = new SearchService(database);

        var byParty = await search.SearchAsync("آلفا");
        Assert.Contains(byParty, x => x.Kind == "party" && x.Title == "شرکت آلفا");

        var byProduct = await search.SearchAsync("K-10");
        Assert.Contains(byProduct, x => x.Kind == "product" && x.Title == "لپ‌تاپ حرفه‌ای");

        var byCheque = await search.SearchAsync("CH-900");
        Assert.Contains(byCheque, x => x.Kind == "cheque");

        // A literal percent sign must not act as a wildcard.
        var wildcard = await search.SearchAsync("%");
        Assert.Empty(wildcard);

        Assert.Empty(await search.SearchAsync("   "));
    }

    [Fact]
    public async Task Reminders_IncludeOverdueAndUpcomingCheques_ButNotDistantOnes()
    {
        using var temp = new TempDatabase();
        var database = new SqliteDatabase(temp.Path);
        await new DatabaseInitializer(database, seedDemoData: false).InitializeAsync();
        var today = DateTime.Today;
        await using (var c = await database.OpenAsync())
        {
            await ExecuteAsync(c, $"""
                INSERT INTO parties(code, name, type, created_at) VALUES('P-1', 'شرکت آلفا', 1, '{Iso(today)}');
                INSERT INTO cheques(number, serial, direction, status, party_id, bank_name, amount,
                                    issue_date, due_date, created_at)
                    VALUES('CH-OVERDUE', '', 1, 1, 1, 'بانک ملت', 1000000000,
                           '{Iso(today.AddDays(-20))}', '{Iso(today.AddDays(-2))}', '{Iso(today)}');
                INSERT INTO cheques(number, serial, direction, status, party_id, bank_name, amount,
                                    issue_date, due_date, created_at)
                    VALUES('CH-SOON', '', 2, 1, 1, 'بانک صادرات', 800000000,
                           '{Iso(today)}', '{Iso(today.AddDays(3))}', '{Iso(today)}');
                INSERT INTO cheques(number, serial, direction, status, party_id, bank_name, amount,
                                    issue_date, due_date, created_at)
                    VALUES('CH-LATER', '', 1, 1, 1, 'بانک ملت', 400000000,
                           '{Iso(today)}', '{Iso(today.AddDays(40))}', '{Iso(today)}');
                """);
        }

        var summary = await new ReminderService(database).GetAsync(7);

        Assert.Equal(2, summary.TotalCount);
        Assert.Equal(1, summary.OverdueCount);
        Assert.Equal(1, summary.DueSoonCount);
        Assert.Contains(summary.Items, x => x.Title.Contains("CH-OVERDUE") && x.IsOverdue);
        Assert.Contains(summary.Items, x => x.Title.Contains("CH-SOON") && !x.IsOverdue);
        Assert.DoesNotContain(summary.Items, x => x.Title.Contains("CH-LATER"));
        Assert.Equal(18_000_000m, summary.TotalAmount);
    }

    private static string Iso(DateTime date) =>
        date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using var cmd = connection.CreateCommand();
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
