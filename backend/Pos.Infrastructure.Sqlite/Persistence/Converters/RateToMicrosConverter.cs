using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Pos.Infrastructure.Sqlite.Persistence.Converters;

/// <summary>
/// Guarda una tasa como entero en millonésimas: 36,5432 → 36 543 200.
/// </summary>
/// <remarks>
/// Seis decimales cubren cualquier tasa de bolívares sin perder precisión útil, y el entero
/// evita el mapeo de <c>decimal</c> a TEXT en SQLite.
/// </remarks>
public sealed class RateToMicrosConverter : ValueConverter<decimal, long>
{
    private const decimal Scale = 1_000_000m;

    public RateToMicrosConverter()
        : base(
            rate => (long)decimal.Round(rate * Scale, 0, MidpointRounding.AwayFromZero),
            micros => micros / Scale)
    {
    }
}
