namespace Dakhl.Infrastructure;

internal static class NumberSequence
{
    public static async Task<string> NextAsync(SqliteConnection connection, SqliteTransaction? tx, string prefix, int width = 4)
    {
        var cmd = connection.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            INSERT INTO document_sequences(prefix, next_value) VALUES($p, 1)
            ON CONFLICT(prefix) DO NOTHING;
            UPDATE document_sequences SET next_value = next_value + 1 WHERE prefix = $p;
            SELECT next_value - 1 FROM document_sequences WHERE prefix = $p;
            """;
        cmd.Parameters.AddWithValue("$p", prefix);
        var value = Convert.ToInt64(await cmd.ExecuteScalarAsync() ?? 1L);
        return $"{prefix}-{value.ToString().PadLeft(width, '0')}";
    }

    public static string YearPrefix(string prefix, DateTime date) =>
        $"{prefix}-{PersianDateUtil.Year(date):0000}";
}
