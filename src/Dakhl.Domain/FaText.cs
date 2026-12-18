using System.Globalization;

namespace Dakhl.Domain;

/// <summary>
/// Formats numbers and dates with Persian (Farsi) digits for display.
/// All culture-specific grouping/decimal separators still come from fa-IR.
/// </summary>
public static class FaText
{
    private static readonly CultureInfo Fa = CultureInfo.GetCultureInfo("fa-IR");

    /// <summary>Converts ASCII and Arabic-Indic digits to Persian digits.</summary>
    public static string Digits(string? input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? string.Empty;

        var chars = input.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var ch = chars[i];
            if (ch is >= '0' and <= '9')
                chars[i] = (char)('۰' + (ch - '0'));
            else if (ch is >= '٠' and <= '٩')
                chars[i] = (char)('۰' + (ch - '٠'));
        }
        return new string(chars);
    }

    /// <summary>Converts Persian/Arabic-Indic digits to ASCII digits for parsing.</summary>
    public static string NormalizeDigits(string? input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? string.Empty;

        var chars = input.ToCharArray();
        for (var i = 0; i < chars.Length; i++)
        {
            var ch = chars[i];
            if (ch is >= '۰' and <= '۹')
                chars[i] = (char)('0' + (ch - '۰'));
            else if (ch is >= '٠' and <= '٩')
                chars[i] = (char)('0' + (ch - '٠'));
        }
        return new string(chars);
    }

    public static string Number(decimal value, string format = "N0") =>
        Digits(value.ToString(format, Fa));

    public static string Number(double value, string format = "N0") =>
        Digits(value.ToString(format, Fa));

    public static string Number(int value) => Digits(value.ToString(Fa));

    public static string Number(long value) => Digits(value.ToString(Fa));

    public static string Date(DateTime value, string format = "yyyy/MM/dd") =>
        Digits(value.ToString(format, Fa));
}
