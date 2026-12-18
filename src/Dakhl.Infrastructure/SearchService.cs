using System.Globalization;
using Dakhl.Application;
using Dakhl.Domain;

namespace Dakhl.Infrastructure;

/// <summary>
/// Lightweight full-text search across the records a user is most likely to
/// look up: parties, products, invoices and cheques. Results are capped per
/// category so a single keystroke stays fast even on large databases.
/// </summary>
public sealed class SearchService : ISearchService
{
    private static readonly CultureInfo Fa = CultureInfo.GetCultureInfo("fa-IR");
    private readonly SqliteDatabase _database;

    public SearchService(SqliteDatabase database) => _database = database;

    public async Task<List<SearchResult>> SearchAsync(string term, int limit = 8, CancellationToken ct = default)
    {
        var results = new List<SearchResult>();
        term = (term ?? "").Trim();
        if (term.Length == 0) return results;
        limit = Math.Clamp(limit, 1, 50);

        await using var c = await _database.OpenAsync(ct);
        var like = LikePattern(term);

        await AddPartiesAsync(c, like, limit, results, ct);
        await AddProductsAsync(c, like, limit, results, ct);
        await AddInvoicesAsync(c, like, limit, results, ct);
        await AddChequesAsync(c, like, limit, results, ct);
        return results;
    }

    private static async Task AddPartiesAsync(SqliteConnection c, string like, int limit,
        List<SearchResult> results, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, code, name, type, phone, mobile
            FROM parties
            WHERE is_active=1 AND (name LIKE $like ESCAPE '\' OR code LIKE $like ESCAPE '\'
                OR phone LIKE $like ESCAPE '\' OR mobile LIKE $like ESCAPE '\')
            ORDER BY name LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$like", like);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var type = (PartyType)SqliteRead.Int(r, "type");
            var contact = SqliteRead.Str(r, "mobile") ?? SqliteRead.Str(r, "phone");
            results.Add(new SearchResult
            {
                Kind = "party",
                Id = SqliteRead.Int(r, "id"),
                Badge = PartyTypeName(type),
                Title = FaText.Digits(SqliteRead.Str(r, "name", "")),
                Subtitle = string.Join("  ·  ", new[]
                {
                    FaText.Digits(SqliteRead.Str(r, "code", "")),
                    string.IsNullOrWhiteSpace(contact) ? "" : FaText.Digits(contact)
                }.Where(x => !string.IsNullOrWhiteSpace(x)))
            });
        }
    }

    private static async Task AddProductsAsync(SqliteConnection c, string like, int limit,
        List<SearchResult> results, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT id, code, name, category, sale_price, is_service
            FROM products
            WHERE is_active=1 AND (name LIKE $like ESCAPE '\' OR code LIKE $like ESCAPE '\'
                OR barcode LIKE $like ESCAPE '\' OR category LIKE $like ESCAPE '\')
            ORDER BY name LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$like", like);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var service = SqliteRead.Int(r, "is_service") != 0;
            var price = Money.FromScalar(r.IsDBNull(r.GetOrdinal("sale_price")) ? null : r.GetInt64(r.GetOrdinal("sale_price")));
            results.Add(new SearchResult
            {
                Kind = "product",
                Id = SqliteRead.Int(r, "id"),
                Badge = service ? "خدمت" : "کالا",
                Title = FaText.Digits(SqliteRead.Str(r, "name", "")),
                Subtitle = string.Join("  ·  ", new[]
                {
                    FaText.Digits(SqliteRead.Str(r, "code", "")),
                    FaText.Digits(SqliteRead.Str(r, "category", "")),
                    price > 0 ? MoneyText(price) : ""
                }.Where(x => !string.IsNullOrWhiteSpace(x)))
            });
        }
    }

    private static async Task AddInvoicesAsync(SqliteConnection c, string like, int limit,
        List<SearchResult> results, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT i.id, i.number, i.invoice_type, i.invoice_date, i.total, p.name AS party_name
            FROM invoices i JOIN parties p ON p.id=i.party_id
            WHERE i.number LIKE $like ESCAPE '\' OR p.name LIKE $like ESCAPE '\'
                OR i.description LIKE $like ESCAPE '\'
            ORDER BY i.invoice_date DESC, i.id DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$like", like);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var type = (InvoiceType)SqliteRead.Int(r, "invoice_type");
            results.Add(new SearchResult
            {
                Kind = "invoice",
                Id = SqliteRead.Int(r, "id"),
                Badge = type switch
                {
                    InvoiceType.Sale => "فروش",
                    InvoiceType.Purchase => "خرید",
                    InvoiceType.SaleReturn => "برگشت فروش",
                    InvoiceType.PurchaseReturn => "برگشت خرید",
                    _ => "فاکتور"
                },
                Title = "فاکتور " + FaText.Digits(SqliteRead.Str(r, "number", "")),
                Subtitle = string.Join("  ·  ", new[]
                {
                    FaText.Digits(SqliteRead.Str(r, "party_name", "")),
                    DateText(SqliteRead.Date(r, "invoice_date")),
                    MoneyText(SqliteRead.Money(r, "total"))
                }.Where(x => !string.IsNullOrWhiteSpace(x)))
            });
        }
    }

    private static async Task AddChequesAsync(SqliteConnection c, string like, int limit,
        List<SearchResult> results, CancellationToken ct)
    {
        await using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT ch.id, ch.number, ch.serial, ch.direction, ch.due_date, ch.amount, p.name AS party_name
            FROM cheques ch LEFT JOIN parties p ON p.id=ch.party_id
            WHERE ch.number LIKE $like ESCAPE '\' OR ch.serial LIKE $like ESCAPE '\'
                OR ch.bank_name LIKE $like ESCAPE '\' OR p.name LIKE $like ESCAPE '\'
            ORDER BY ch.due_date DESC LIMIT $limit;
            """;
        cmd.Parameters.AddWithValue("$like", like);
        cmd.Parameters.AddWithValue("$limit", limit);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var direction = (ChequeDirection)SqliteRead.Int(r, "direction");
            results.Add(new SearchResult
            {
                Kind = "cheque",
                Id = SqliteRead.Int(r, "id"),
                Badge = direction == ChequeDirection.Received ? "چک دریافتی" : "چک پرداختی",
                Title = "چک " + FaText.Digits(SqliteRead.Str(r, "number", "")),
                Subtitle = string.Join("  ·  ", new[]
                {
                    FaText.Digits(SqliteRead.Str(r, "party_name", "")),
                    DateText(SqliteRead.Date(r, "due_date")),
                    MoneyText(SqliteRead.Money(r, "amount"))
                }.Where(x => !string.IsNullOrWhiteSpace(x)))
            });
        }
    }

    private static string PartyTypeName(PartyType type) => type switch
    {
        PartyType.Customer => "مشتری",
        PartyType.Supplier => "تامین‌کننده",
        PartyType.Both => "مشتری/تامین‌کننده",
        PartyType.Employee => "کارمند",
        PartyType.Shareholder => "سهامدار",
        _ => "شخص"
    };

    private static string MoneyText(decimal value) =>
        FaText.Number(value) + " ریال";

    private static string DateText(DateTime date) =>
        date == DateTime.MinValue ? "" : FaText.Date(date);

    private static string LikePattern(string term)
    {
        var normalized = FaText.NormalizeDigits(term);
        return "%" + normalized.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";
    }
}
