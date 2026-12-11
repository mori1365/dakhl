using System.Globalization;
using System.Windows.Data;
using Dakhl.Domain;

namespace Dakhl.Desktop.Infrastructure;

/// <summary>
/// Resolves a logo for a <see cref="BankAccount"/> (using its stored bank code,
/// with a name fallback for older rows) or for a raw bank code / name string.
/// </summary>
public sealed class BankLogoConverter : IValueConverter
{
    public object? Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var code = value switch
        {
            BankAccount bank => string.IsNullOrWhiteSpace(bank.BankCode)
                ? BankCatalog.ResolveCode(bank.BankName)
                : bank.BankCode,
            string text => BankCatalog.Find(text) is not null ? text : BankCatalog.ResolveCode(text),
            _ => null
        };
        return BankLogoProvider.Get(code);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
