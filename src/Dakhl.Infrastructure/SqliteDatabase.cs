using Dakhl.Application;

namespace Dakhl.Infrastructure;

public sealed class SqliteDatabase
{
    public string DatabasePath { get; }

    public SqliteDatabase(string? databasePath = null)
    {
        DatabasePath = databasePath ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Dakhl", "data", "dakhl.db");
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);
    }

    public string ConnectionString =>
        new SqliteConnectionStringBuilder
        {
            DataSource = DatabasePath,
            ForeignKeys = true,
            Pooling = true,
            Cache = SqliteCacheMode.Shared
        }.ToString();

    public async Task<SqliteConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(ConnectionString);
        await connection.OpenAsync(ct);
        await using var pragma = connection.CreateCommand();
        pragma.CommandText = "PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        await pragma.ExecuteNonQueryAsync(ct);
        return connection;
    }

    public async Task<SqliteConnection> OpenWithTransactionAsync(CancellationToken ct = default)
    {
        var connection = await OpenAsync(ct);
        return connection;
    }
}

internal static class SqliteRead
{
    public static string? Str(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetString(i);
    }

    public static string Str(SqliteDataReader r, string column, string fallback)
        => Str(r, column) ?? fallback;

    public static int Int(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? 0 : r.GetInt32(i);
    }

    public static int? IntNull(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? null : r.GetInt32(i);
    }

    public static long Long(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return r.IsDBNull(i) ? 0 : r.GetInt64(i);
    }

    public static decimal Dec(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        if (r.IsDBNull(i)) return 0m;
        return r.GetValue(i) switch
        {
            long l => l,
            int n => n,
            double d => (decimal)d,
            decimal m => m,
            string s when decimal.TryParse(s, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out var parsed) => parsed,
            var other => Convert.ToDecimal(other, System.Globalization.CultureInfo.InvariantCulture)
        };
    }

    /// <summary>Reads a money column; integer columns are minor units, legacy REAL columns are Rial.</summary>
    public static decimal Money(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        if (r.IsDBNull(i)) return 0m;
        return r.GetValue(i) switch
        {
            long l => global::Dakhl.Infrastructure.Money.FromMinor(l),
            int n => global::Dakhl.Infrastructure.Money.FromMinor(n),
            double d => (decimal)d,
            decimal m => m,
            var other => Convert.ToDecimal(other, System.Globalization.CultureInfo.InvariantCulture)
        };
    }

    public static decimal DecText(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        if (r.IsDBNull(i)) return 0m;
        var value = r.GetValue(i);
        return decimal.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out var d) ? d : 0m;
    }

    public static bool Bool(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        return !r.IsDBNull(i) && r.GetInt32(i) != 0;
    }

    public static DateTime Date(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        if (r.IsDBNull(i)) return DateTime.MinValue;
        var text = r.GetString(i);
        return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeLocal, out var dt) ? dt : DateTime.MinValue;
    }

    public static DateTime? DateNull(SqliteDataReader r, string column)
    {
        var i = r.GetOrdinal(column);
        if (r.IsDBNull(i)) return null;
        var text = r.GetString(i);
        return DateTime.TryParse(text, System.Globalization.CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.AssumeLocal, out var dt) ? dt : null;
    }

    public static string Iso(DateTime date) => date.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    public static string IsoDate(DateTime date) => date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
    public static object DbDate(DateTime date) => Iso(date);
    public static object DbDate(DateTime? date) => date.HasValue ? Iso(date.Value) : DBNull.Value;
}
