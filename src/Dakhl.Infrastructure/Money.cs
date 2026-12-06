namespace Dakhl.Infrastructure;

/// <summary>
/// Monetary values are persisted as integer minor units (Rial x 100) so that
/// addition, subtraction and SQL aggregates stay exact. Domain objects keep
/// using <see cref="decimal"/>; this type only guards the database boundary.
/// </summary>
internal static class Money
{
    public const long Scale = 100;

    public static long ToMinor(decimal value) =>
        (long)decimal.Round(value * Scale, 0, MidpointRounding.AwayFromZero);

    public static decimal FromMinor(long value) => value / (decimal)Scale;

    public static decimal Round(decimal value) =>
        decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    /// <summary>Parameter value for a money column.</summary>
    public static long Param(decimal value) => ToMinor(value);

    /// <summary>Converts a scalar returned by ExecuteScalar (or NULL) back to Rial.</summary>
    public static decimal FromScalar(object? value) => value switch
    {
        null or DBNull => 0m,
        long l => FromMinor(l),
        int i => FromMinor(i),
        // Legacy databases stored money in REAL columns; keep them readable.
        double d => (decimal)d,
        decimal m => m,
        _ => Convert.ToDecimal(value, System.Globalization.CultureInfo.InvariantCulture)
    };
}
