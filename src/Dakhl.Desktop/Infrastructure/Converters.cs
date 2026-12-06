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
            "Posted" or "Cleared" or "Paid" or "Completed" or "Receipt" => Brush(UseBackground ? "#E7F8F1" : "#087F5B"),
            "Pending" or "ChequePending" or "Active" or "Draft" or "Transfer" => Brush(UseBackground ? "#FFF6E8" : "#D97706"),
            "Overdue" or "Bounced" or "Cancelled" or "Reversed" or "Payment" => Brush(UseBackground ? "#FFF0F0" : "#E03131"),
            "PartiallyPaid" => Brush(UseBackground ? "#EDF5FF" : "#1C7ED6"),
            _ => Brush(UseBackground ? "#F1F3F5" : "#6B7C93")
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
        var hex = UseBackground ? (isReceived ? "#E7F8F1" : "#FFF6E8") : (isReceived ? "#087F5B" : "#D97706");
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
        var hex = UseBackground ? (isSale ? "#EDF5FF" : "#F3F0FF") : (isSale ? "#1C7ED6" : "#7048E8");
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolToBrushConverter : IValueConverter
{
    public string TrueBrush { get; set; } = "#0E9F6E";
    public string FalseBrush { get; set; } = "#E03131";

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
            "Customer" => ("#1C7ED6", "#EDF5FF"),
            "Supplier" => ("#7048E8", "#F3F0FF"),
            "Both" => ("#087F5B", "#E7F8F1"),
            "Employee" => ("#D97706", "#FFF6E8"),
            "Shareholder" => ("#D6336C", "#FFF0F6"),
            _ => ("#6B7C93", "#F1F3F5")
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
            "Receipt" or "Deposit" => ("#087F5B", "#E7F8F1"),
            "Payment" or "Withdrawal" => ("#E03131", "#FFF0F0"),
            "Transfer" => ("#1C7ED6", "#EDF5FF"),
            _ => ("#6B7C93", "#F1F3F5")
        };
        return new SolidColorBrush((Color)ColorConverter.ConvertFromString(UseBackground ? bg : fg));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
