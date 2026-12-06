using Pos.Domain.Catalog;
using Pos.Domain.Settings;

namespace Pos.Domain.Pricing;

/// <summary>
/// Precio resuelto con la tasa que se aplicó. Se congela en la línea del carrito para poder
/// auditar la venta meses después, cuando la tasa ya sea otra.
/// </summary>
public readonly record struct ResolvedPrice(
    long Minor,
    RateSource? Source,
    decimal? Rate,
    long? Version);

/// <summary>
/// Convierte el precio de una presentación al importe que se cobra en bolívares.
/// </summary>
/// <remarks>
/// <para>
/// Un producto puede estar fijo en Bs o referenciado en dólares/euros. En el segundo caso, el
/// precio se recalcula con la tasa vigente: actualizar la tasa actualiza el catálogo entero sin
/// tocar producto por producto.
/// </para>
/// <para>
/// El redondeo se aplica sobre el precio unitario en bolívares, no sobre el total, para que la
/// góndola y el ticket digan lo mismo.
/// </para>
/// </remarks>
public static class PriceResolver
{
    public static long Resolve(
        ProductVariant variant,
        IReadOnlyDictionary<RateSource, decimal> rates,
        int roundingMinor)
    {
        var quotes = rates.ToDictionary(x => x.Key, x => new RateQuote(x.Value, 0));

        return ResolveDetailed(variant, quotes, roundingMinor).Minor;
    }

    /// <summary>Es como <see cref="Resolve"/> pero devuelve también la tasa aplicada.</summary>
    public static ResolvedPrice ResolveDetailed(
        ProductVariant variant,
        IReadOnlyDictionary<RateSource, RateQuote> rates,
        int roundingMinor)
    {
        if (variant.PriceMode == PriceMode.FixedVes)
        {
            return new ResolvedPrice(variant.PriceMinor, null, null, null);
        }

        var source = SourceFor(variant.PriceMode);

        if (!rates.TryGetValue(source, out var quote) || quote.Rate <= 0m)
        {
            // Sin tasa no se puede convertir: se devuelve el precio fijo como respaldo visible.
            return new ResolvedPrice(variant.PriceMinor, null, null, null);
        }

        var bolivares = variant.ReferenceMinor / 100m * quote.Rate;
        var minor = (long)decimal.Round(bolivares * 100m, 0, MidpointRounding.AwayFromZero);

        return new ResolvedPrice(
            Redondear(minor, roundingMinor),
            source,
            quote.Rate,
            quote.Version);
    }

    /// <summary>Redondea al múltiplo configurado (0,10 Bs = 10 unidades mínimas).</summary>
    public static long Redondear(long minor, int step)
    {
        if (step <= 1)
        {
            return minor;
        }

        return (long)Math.Round(minor / (double)step, MidpointRounding.AwayFromZero) * step;
    }

    public static RateSource SourceFor(PriceMode mode) => mode switch
    {
        PriceMode.FromUsd => RateSource.BcvUsd,
        PriceMode.FromEur => RateSource.BcvEur,
        _ => RateSource.Manual,
    };
}
