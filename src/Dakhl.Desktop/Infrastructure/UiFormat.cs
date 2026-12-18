using System.Globalization;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

public static class UiFormat
{
    public static string Money(decimal value) => FaText.Number(value);
    public static string MoneyWithUnit(decimal value) => $"{FaText.Number(value)} ریال";
    public static string Number(decimal value) => FaText.Number(value);
    public static string Number(int value) => FaText.Number(value);
    public static string Number(decimal value, string format) => FaText.Number(value, format);
    public static string Percent(decimal value) => $"{FaText.Number(value, "N1")}٪";
    public static string Date(DateTime value) =>
        value.Year < 2 ? "—" : FaText.Date(value);
    public static string DateLong(DateTime value) =>
        value.Year < 2 ? "بدون تاریخ" : FaText.Date(value, "dddd d MMMM yyyy");
    public static string DateTimeShort(DateTime value) =>
        value.Year < 2 ? "—" : FaText.Date(value, "yyyy/MM/dd HH:mm");

    public static string PersianDigits(string input) => FaText.Digits(input);

    public static decimal ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;
        var normalized = FaText.NormalizeDigits(text)
            .Replace("٬", "")
            .Replace(" ", "")
            .Replace("ریال", "")
            .Trim();

        normalized = normalized.Replace('٫', '.').Replace('،', '.').Replace('/', '.');

        if (normalized.Contains(','))
        {
            var dotCount = normalized.Count(c => c == '.');
            var commaCount = normalized.Count(c => c == ',');
            normalized = (dotCount == 0 && commaCount == 1)
                ? normalized.Replace(',', '.')
                : normalized.Replace(",", "");
        }

        return decimal.TryParse(normalized, NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value : 0m;
    }

    public static bool TryParseInt(string? text, out int value) =>
        int.TryParse(FaText.NormalizeDigits(text)?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

    public static string TryAmountText(string? text) => Money(ParseAmount(text));
}
