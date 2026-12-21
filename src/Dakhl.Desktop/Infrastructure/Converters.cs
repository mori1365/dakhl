using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is Visibility.Collapsed;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is null ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class InverseNullToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is null ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class MoneyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var d = value is decimal dec ? dec : System.Convert.ToDecimal(value ?? 0m, CultureInfo.InvariantCulture);
        var text = Dakhl.Domain.FaText.Number(d);
        return parameter is string suffix ? $"{text} {suffix}" : text;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => UiFormat.ParseAmount(value?.ToString());
}

public sealed class NumberConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var d = value is decimal dec ? dec : System.Convert.ToDecimal(value ?? 0m, CultureInfo.InvariantCulture);
        var format = parameter is string f && !string.IsNullOrWhiteSpace(f) ? f : "N0";
        return Dakhl.Domain.FaText.Number(d, format);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => UiFormat.ParseAmount(value?.ToString());
}

public sealed class PercentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var d = value is decimal dec ? dec : 0m;
        return Dakhl.Domain.FaText.Number(d, "N1") + "٪";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => 0m;
}

/// <summary>Formats DateTime/DateTime? values with Persian calendar and Persian digits.</summary>
public sealed class PersianDateConverter : IValueConverter
{
    public string Format { get; set; } = "yyyy/MM/dd";

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is DateTime date)
            return date.Year < 2 ? "—" : Dakhl.Domain.FaText.Date(date, Format);
        if (value is DateTimeOffset offset)
            return offset.Year < 2 ? "—" : Dakhl.Domain.FaText.Date(offset.DateTime, Format);
        return string.Empty;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

/// <summary>Converts any Latin/Arabic digits inside a text value to Persian digits.</summary>
public sealed class PersianDigitsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => Dakhl.Domain.FaText.Digits(value?.ToString());

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class StatusBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value?.ToString() ?? "";
        return key switch
        {
            "Posted" or "Cleared" or "Paid" or "Completed" or "Receipt" or "Converted" =>
                ThemeBrushes.Get(UseBackground ? "SuccessSoftBrush" : "SuccessBrush", UseBackground ? "#ECFDF5" : "#059669"),
            "Pending" or "ChequePending" or "Active" or "Draft" or "Transfer" or "Proforma" =>
                ThemeBrushes.Get(UseBackground ? "WarningSoftBrush" : "WarningBrush", UseBackground ? "#FFF7ED" : "#D97706"),
            "Overdue" or "Bounced" or "Cancelled" or "Reversed" or "Payment" =>
                ThemeBrushes.Get(UseBackground ? "DangerSoftBrush" : "DangerBrush", UseBackground ? "#FEF2F2" : "#DC2626"),
            "PartiallyPaid" =>
                ThemeBrushes.Get(UseBackground ? "PrimarySoftBrush" : "PrimaryBrush", UseBackground ? "#EFF6FF" : "#2563EB"),
            _ => ThemeBrushes.Get(UseBackground ? "MutedSoftBrush" : "MutedBrush", UseBackground ? "#F3F4F6" : "#6B7280")
        };
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class DirectionBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var isReceived = value?.ToString() == "Received";
        return isReceived
            ? ThemeBrushes.Get(UseBackground ? "SuccessSoftBrush" : "SuccessBrush", UseBackground ? "#ECFDF5" : "#059669")
            : ThemeBrushes.Get(UseBackground ? "WarningSoftBrush" : "WarningBrush", UseBackground ? "#FFF7ED" : "#D97706");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InvoiceTypeBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var isSale = value?.ToString() == "Sale";
        return isSale
            ? ThemeBrushes.Get(UseBackground ? "PrimarySoftBrush" : "PrimaryBrush", UseBackground ? "#EFF6FF" : "#2563EB")
            : ThemeBrushes.Get(UseBackground ? "TealSoftBrush" : "TealBrush", UseBackground ? "#F0FDFA" : "#0D9488");
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToBrushConverter : IValueConverter
{
    public string TrueBrush { get; set; } = "#059669";
    public string FalseBrush { get; set; } = "#DC2626";
    public string? TrueResourceKey { get; set; }
    public string? FalseResourceKey { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var b = value is bool v && v;
        return ThemeBrushes.Get(b ? TrueResourceKey : FalseResourceKey, b ? TrueBrush : FalseBrush);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class FirstLetterConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var name = value?.ToString()?.Trim() ?? "";
        return name.Length == 0 ? "؟" : name[..1];
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class PartyTypeBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var type = value?.ToString() ?? "";
        var (fgKey, bgKey, fg, bg) = type switch
        {
            "Customer" => ("PrimaryBrush", "PrimarySoftBrush", "#2563EB", "#EFF6FF"),
            "Supplier" => ("TealBrush", "TealSoftBrush", "#0D9488", "#F0FDFA"),
            "Both" => ("SuccessBrush", "SuccessSoftBrush", "#059669", "#ECFDF5"),
            "Employee" => ("WarningBrush", "WarningSoftBrush", "#D97706", "#FFF7ED"),
            "Shareholder" => ("DangerBrush", "DangerSoftBrush", "#E11D48", "#FFF1F2"),
            _ => ("MutedBrush", "MutedSoftBrush", "#6B7280", "#F5F6FA")
        };
        return ThemeBrushes.Get(UseBackground ? bgKey : fgKey, UseBackground ? bg : fg);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToActiveNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is true ? "فعال" : "غیرفعال";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class EnumMatchToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var expected = parameter?.ToString() ?? "";
        var actual = value?.ToString() ?? "";
        var matches = expected.Split('|', StringSplitOptions.RemoveEmptyEntries).Contains(actual);
        if (Invert) matches = !matches;
        return matches ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class JournalSourceNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value?.ToString() switch
    {
        "Manual" => "دستی",
        "Opening" => "افتتاحیه",
        "Invoice" => "فاکتور",
        "Transaction" => "تراکنش",
        "Cheque" => "چک",
        "Installment" => "قسط",
        "Closing" => "بستن سال",
        "Depreciation" => "استهلاک",
        "Payroll" => "حقوق",
        _ => "—"
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class TreasuryAccountNameConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is not CashTransaction transaction) return "—";
        if (!string.IsNullOrWhiteSpace(transaction.CashboxName)) return "صندوق — " + transaction.CashboxName;
        if (!string.IsNullOrWhiteSpace(transaction.BankName)) return "بانک — " + transaction.BankName;
        return "—";
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class CashTransactionTypeBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var type = value?.ToString() ?? "";
        var (fgKey, bgKey, fg, bg) = type switch
        {
            "Receipt" or "Deposit" => ("SuccessBrush", "SuccessSoftBrush", "#059669", "#ECFDF5"),
            "Payment" or "Withdrawal" => ("DangerBrush", "DangerSoftBrush", "#DC2626", "#FEF2F2"),
            "Transfer" => ("PrimaryBrush", "PrimarySoftBrush", "#2563EB", "#EFF6FF"),
            _ => ("MutedBrush", "MutedSoftBrush", "#6B7280", "#F5F6FA")
        };
        return ThemeBrushes.Get(UseBackground ? bgKey : fgKey, UseBackground ? bg : fg);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

internal static class ThemeBrushes
{
    /// <summary>
    /// Resolves a palette brush so converter-driven badges follow the active theme.
    /// Falls back to the light hex when resources are not ready (designer, startup).
    /// </summary>
    public static SolidColorBrush Get(string? key, string fallback)
    {
        if (!string.IsNullOrEmpty(key) &&
            System.Windows.Application.Current?.TryFindResource(key) is SolidColorBrush brush)
            return brush;

        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(fallback));
    }
}
