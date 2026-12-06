using System.Globalization;

namespace Dakhl.Desktop.Infrastructure;

public static class UiFormat
{
    private static readonly CultureInfo Persian = CultureInfo.GetCultureInfo("fa-IR");

    public static string Money(decimal value) => value.ToString("N0", Persian);
    public static string MoneyWithUnit(decimal value) => $"{value:N0} تومان";
    public static string Number(decimal value) => value.ToString("N0", Persian);
    public static string Percent(decimal value) => $"{value:N1}٪";
    public static string Date(DateTime value) =>
        value.Year < 2 ? "—" : value.ToString("yyyy/MM/dd", Persian);
    public static string DateLong(DateTime value) =>
        value.Year < 2 ? "بدون تاریخ" : value.ToString("dddd d MMMM yyyy", Persian);
    public static string DateTimeShort(DateTime value) =>
        value.Year < 2 ? "—" : value.ToString("yyyy/MM/dd HH:mm", Persian);

    public static string PersianDigits(string input)
    {
        var map = new Dictionary<char, char>
        {
            ['0'] = '۰', ['1'] = '۱', ['2'] = '۲', ['3'] = '۳', ['4'] = '۴',
            ['5'] = '۵', ['6'] = '۶', ['7'] = '۷', ['8'] = '۸', ['9'] = '۹'
        };
        return new string(input.Select(ch => map.TryGetValue(ch, out var p) ? p : ch).ToArray());
    }

    public static decimal ParseAmount(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0m;
        var normalized = text.Replace("٬", "").Replace(",", "").Replace("،", "").Replace(" ", "")
            .Replace("تومان", "").Replace("ریال", "");
        var chars = normalized.Select(ch => ch switch
        {
            '۰' => '0', '۱' => '1', '۲' => '2', '۳' => '3', '۴' => '4',
            '۵' => '5', '۶' => '6', '۷' => '7', '۸' => '8', '۹' => '9',
            '٫' => '.', '،' => '.', _ => ch
        }).ToArray();
        return decimal.TryParse(new string(chars), NumberStyles.Any, CultureInfo.InvariantCulture, out var value)
            ? value : 0m;
    }

    public static string TryAmountText(string? text) => Money(ParseAmount(text));
}
