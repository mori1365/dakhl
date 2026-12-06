using Dakhl.Infrastructure;
using Xunit;

namespace Dakhl.Tests;

public sealed class MoneyTests
{
    [Theory]
    [InlineData("0", 0)]
    [InlineData("1", 100)]
    [InlineData("1234.56", 123456)]
    [InlineData("1234.567", 123457)]
    [InlineData("-1234.565", -123457)]
    public void ToMinor_ConvertsRialToIntegerMinorUnits(string value, long expected)
    {
        var amount = decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture);
        Assert.Equal(expected, Money.ToMinor(amount));
        Assert.Equal(expected, Money.Param(amount));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(123456)]
    [InlineData(-500)]
    public void FromMinor_RoundTrips(long minor)
    {
        Assert.Equal(minor, Money.ToMinor(Money.FromMinor(minor)));
    }

    [Fact]
    public void Round_UsesTwoDecimalsAwayFromZero()
    {
        Assert.Equal(1.24m, Money.Round(1.235m));
        Assert.Equal(-1.24m, Money.Round(-1.235m));
    }

    [Fact]
    public void FromScalar_UnderstandsIntegerMinorUnitsAndLegacyDoubles()
    {
        Assert.Equal(0m, Money.FromScalar(null));
        Assert.Equal(0m, Money.FromScalar(DBNull.Value));
        Assert.Equal(123.45m, Money.FromScalar(12345L));
        Assert.Equal(123.45m, Money.FromScalar(12345));
        Assert.Equal(123.45m, Money.FromScalar(123.45d));
    }
}
