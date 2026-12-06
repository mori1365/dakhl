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
        var text = d.ToString("N0", CultureInfo.GetCultureInfo("fa-IR"));
        return parameter is string suffix ? $"{text} {suffix}" : text;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => decimal.TryParse(value?.ToString(), NumberStyles.Any, CultureInfo.GetCultureInfo("fa-IR"), out var d) ? d : 0m;
}

public sealed class NumberConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var d = value is decimal dec ? dec : System.Convert.ToDecimal(value ?? 0m, CultureInfo.InvariantCulture);
        return d.ToString("N0", CultureInfo.GetCultureInfo("fa-IR"));
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => decimal.TryParse(value?.ToString(), NumberStyles.Any, CultureInfo.GetCultureInfo("fa-IR"), out var d) ? d : 0m;
}

public sealed class PercentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var d = value is decimal dec ? dec : 0m;
        return d.ToString("N1", CultureInfo.GetCultureInfo("fa-IR")) + "٪";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => 0m;
}

public sealed class StatusBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value?.ToString() ?? "";
        return key switch
        {
            "Posted" or "Cleared" or "Paid" or "Completed" or "Receipt" => Brush(UseBackground ? "#ECFDF5" : "#059669"),
            "Pending" or "ChequePending" or "Active" or "Draft" or "Transfer" => Brush(UseBackground ? "#FFF7ED" : "#D97706"),
            "Overdue" or "Bounced" or "Cancelled" or "Reversed" or "Payment" => Brush(UseBackground ? "#FEF2F2" : "#DC2626"),
            "PartiallyPaid" => Brush(UseBackground ? "#EFF6FF" : "#2563EB"),
            _ => Brush(UseBackground ? "#F5F6FA" : "#6B7280")
        };
    }

    private static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class DirectionBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var isReceived = value?.ToString() == "Received";
        var hex = UseBackground ? (isReceived ? "#ECFDF5" : "#FFF7ED") : (isReceived ? "#059669" : "#D97706");
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InvoiceTypeBrushConverter : IValueConverter
{
    public bool UseBackground { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var isSale = value?.ToString() == "Sale";
        var hex = UseBackground ? (isSale ? "#EFF6FF" : "#F5F3FF") : (isSale ? "#2563EB" : "#7C3AED");
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToBrushConverter : IValueConverter
{
    public string TrueBrush { get; set; } = "#059669";
    public string FalseBrush { get; set; } = "#DC2626";

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var b = value is bool v && v;
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(b ? TrueBrush : FalseBrush));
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
        var (fg, bg) = type switch
        {
            "Customer" => ("#2563EB", "#EFF6FF"),
            "Supplier" => ("#7C3AED", "#F5F3FF"),
            "Both" => ("#059669", "#ECFDF5"),
            "Employee" => ("#D97706", "#FFF7ED"),
            "Shareholder" => ("#E11D48", "#FFF1F2"),
            _ => ("#6B7280", "#F5F6FA")
        };
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(UseBackground ? bg : fg));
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
        var (fg, bg) = type switch
        {
            "Receipt" or "Deposit" => ("#059669", "#ECFDF5"),
            "Payment" or "Withdrawal" => ("#DC2626", "#FEF2F2"),
            "Transfer" => ("#2563EB", "#EFF6FF"),
            _ => ("#6B7280", "#F5F6FA")
        };
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(UseBackground ? bg : fg));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
