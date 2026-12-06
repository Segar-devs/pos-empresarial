using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Pos.Infrastructure.Sqlite.Persistence.Converters;

/// <summary>
/// Guarda una tasa como entero en puntos base: 0,16 → 1600.
/// </summary>
/// <remarks>
/// Evita el mapeo de <c>decimal</c> a TEXT en SQLite, que rompe comparaciones y agregaciones.
/// La tasa es un número pequeño, así que cuatro decimales (un punto base) son suficientes.
/// </remarks>
public sealed class RateToBasisPointsConverter : ValueConverter<decimal, int>
{
    private const decimal Scale = 10_000m;

    public RateToBasisPointsConverter()
        : base(
            rate => (int)decimal.Round(rate * Scale, 0, MidpointRounding.AwayFromZero),
            bp => bp / Scale)
    {
    }
}
