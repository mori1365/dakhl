using System.Globalization;

namespace Dakhl.Infrastructure;

/// <summary>
/// Enforces the optional "fiscal period lock": once a date is set in the
/// settings table, no journal entry (and therefore no invoice, treasury
/// transaction, cheque settlement, payroll or closing) may be posted on or
/// before that date.
/// </summary>
internal static class FiscalLock
{
    public const string SettingKey = "fiscal_lock_date";

    public static async Task<DateTime?> GetDateAsync(SqliteConnection connection, CancellationToken ct = default)
    {
        var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_settings WHERE key=$key;";
        cmd.Parameters.AddWithValue("$key", SettingKey);
        var value = await cmd.ExecuteScalarAsync(ct) as string;
        return DateTime.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date)
            ? date.Date
            : null;
    }

    public static async Task EnsureOpenAsync(SqliteConnection connection, DateTime date,
        string action = "ثبت سند", CancellationToken ct = default)
    {
        var lockDate = await GetDateAsync(connection, ct);
        if (lockDate is { } locked && date.Date <= locked)
        {
            throw new InvalidOperationException(
                FaText.Digits($"{action} با تاریخ {PersianDateUtil.Format(date)} ممکن نیست؛ دوره مالی تا "
                + $"{PersianDateUtil.Format(locked)} قفل شده است. "
                + "برای تغییر، از تنظیمات → قفل دوره مالی استفاده کنید."));
        }
    }
}
