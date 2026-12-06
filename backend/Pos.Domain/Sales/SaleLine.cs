using Pos.Domain.Catalog;

namespace Pos.Domain.Sales;

/// <summary>
/// Renglón de una venta, con el precio, el descuento y el impuesto congelados al cobrar.
/// </summary>
/// <remarks>
/// Se copia del carrito en el mismo instante de la venta. Existe por dos razones concretas:
/// el ticket se puede reimprimir años después sin depender del carrito, y una devolución sabe
/// exactamente qué se cobró y cuánto se puede devolver de cada línea.
/// </remarks>
public sealed class SaleLine
{
    public Guid Id { get; init; }

    public Guid SaleId { get; init; }

    /// <summary>Nulo en una línea de importe libre (sin producto).</summary>
    public Guid? ProductVariantId { get; init; }

    public required string Description { get; init; }

    /// <summary>Cantidad en milésimas. 1,350 kg = 1350.</summary>
    public long QuantityMilli { get; init; }

    public long UnitPriceMinor { get; init; }

    public SaleUnit SaleUnit { get; init; } = SaleUnit.Unit;

    /// <summary>Descuento congelado: 1000 = 10 %.</summary>
    public int DiscountBasisPoints { get; init; }

    /// <summary>Importe descontado en unidades mínimas.</summary>
    public long DiscountMinor { get; init; }

    /// <summary>Tasa de impuesto congelada en puntos base: 1600 = 16 %.</summary>
    public int TaxRateBp { get; init; }

    public bool PricesIncludeTax { get; init; }

    public long NetMinor { get; init; }

    public long TaxMinor { get; init; }

    public long TotalMinor { get; init; }

    public string? RateSource { get; init; }

    public long? RateMicros { get; init; }

    public long? RateVersion { get; init; }

    /// <summary>Línea de la venta original que se está devolviendo. Nulo en una venta.</summary>
    public Guid? OriginalSaleLineId { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
