using System.Globalization;

namespace Dakhl.Infrastructure;

public static class PersianDateUtil
{
    private static readonly PersianCalendar Calendar = new();

    public static int Year(DateTime date) => Calendar.GetYear(date);
    public static int Month(DateTime date) => Calendar.GetMonth(date);
    public static int Day(DateTime date) => Calendar.GetDayOfMonth(date);

    public static string Format(DateTime date) =>
        $"{Year(date):0000}/{Month(date):00}/{Day(date):00}";

    public static string FormatLong(DateTime date)
    {
        var month = Month(date);
        var monthName = month switch
        {
            1 => "فروردین", 2 => "اردیبهشت", 3 => "خرداد", 4 => "تیر",
            5 => "مرداد", 6 => "شهریور", 7 => "مهر", 8 => "آبان",
            9 => "آذر", 10 => "دی", 11 => "بهمن", 12 => "اسفند", _ => ""
        };
        return $"{Day(date)} {monthName} {Year(date)}";
    }

    public static DateTime AddMonths(DateTime date, int months) => Calendar.AddMonths(date, months);

    public static DateTime StartOfMonth(DateTime date)
    {
        var year = Year(date);
        var month = Month(date);
        return Calendar.ToDateTime(year, month, 1, 0, 0, 0, 0);
    }

    public static DateTime EndOfMonth(DateTime date) =>
        StartOfMonth(date).AddMonths(1).AddDays(-1);

    public static DateTime StartOfYear(DateTime date)
    {
        var year = Year(date);
        return Calendar.ToDateTime(year, 1, 1, 0, 0, 0, 0);
    }

    public static DateTime EndOfYear(DateTime date)
    {
        var year = Year(date);
        return Calendar.ToDateTime(year, 12, 1, 0, 0, 0, 0)
            .AddMonths(1).AddDays(-1);
    }

    public static (DateTime Start, DateTime End) MonthRange(int year, int month)
    {
        var start = Calendar.ToDateTime(year, month, 1, 0, 0, 0, 0);
        return (start, start.AddMonths(1).AddDays(-1));
    }

    public static DateTime StartOfQuarter(DateTime date)
    {
        var year = Year(date);
        var quarterStartMonth = ((Month(date) - 1) / 3) * 3 + 1;
        return Calendar.ToDateTime(year, quarterStartMonth, 1, 0, 0, 0, 0);
    }

    public static DateTime EndOfQuarter(DateTime date) =>
        StartOfQuarter(date).AddMonths(3).AddDays(-1);
}
