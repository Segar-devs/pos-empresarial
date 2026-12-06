using Pos.Domain.Catalog;
using Pos.Domain.Common;

namespace Pos.Infrastructure.Sqlite.Persistence.Entities;

public enum CartStatus
{
    Open = 0,
    Completed = 1,
    Abandoned = 2,

    /// <summary>Venta apartada: el cliente fue a buscar algo o se le presentó un problema.</summary>
    Held = 3,
}

/// <summary>
/// Venta en curso. Vive en el agente, no en el cliente.
/// </summary>
/// <remarks>
/// El cliente solo muestra una proyección: no suma, no aplica impuestos y no decide el total.
/// Así las reglas existen en un único lugar y el carrito sobrevive al cierre de Electron.
/// </remarks>
public sealed class Cart
{
    public Guid Id { get; init; }

    public required string TerminalId { get; init; }

    public Currency Currency { get; init; }

    public CartStatus Status { get; set; } = CartStatus.Open;

    public DateTimeOffset CreatedAt { get; init; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>Venta generada al cobrar. Sirve para no cobrar dos veces el mismo carrito.</summary>
    public Guid? CompletedSaleId { get; set; }

    /// <summary>Nombre que escribió el cajero al apartar la venta. Opcional.</summary>
    public string? CustomerName { get; set; }

    /// <summary>Cuándo se apartó. Sirve para ordenar la lista de ventas en espera.</summary>
    public DateTimeOffset? HeldAt { get; set; }

    public List<CartLine> Lines { get; init; } = [];
}

/// <summary>
/// Línea del carrito con el precio y el impuesto <b>congelados</b> en el momento de agregarla.
/// </summary>
/// <remarks>
/// Si mañana cambia el precio del producto o la tasa de IVA, esta línea no se mueve. Es lo que
/// permite reimprimir un ticket y que coincida con lo que pagó el cliente.
/// </remarks>
public sealed class CartLine
{
    public Guid Id { get; init; }

    public Guid CartId { get; init; }

    /// <summary>Nulo en una línea de importe libre (sin producto).</summary>
    public Guid? ProductVariantId { get; init; }

    public required string Description { get; init; }

    /// <summary>Cantidad en milésimas. 1,350 kg = 1350.</summary>
    public long QuantityMilli { get; set; }

    /// <summary>Precio unitario congelado, en unidades mínimas.</summary>
    public long UnitPriceMinor { get; init; }

    /// <summary>Descuento de la línea en puntos base: 1000 = 10 %. Se puede cambiar sin recrearla.</summary>
    public int DiscountBasisPoints { get; set; }

    /// <summary>Importe del descuento en unidades mínimas, calculado por el agente.</summary>
    public long DiscountMinor { get; set; }

    /// <summary>Unidad de venta congelada: por unidad o por kilo.</summary>
    public SaleUnit SaleUnit { get; init; } = SaleUnit.Unit;

    /// <summary>Tasa congelada en puntos base: 1600 = 16 %.</summary>
    public int TaxRateBp { get; init; }

    /// <summary>Si el precio unitario ya incluía impuesto cuando se agregó la línea.</summary>
    public bool PricesIncludeTax { get; init; }

    public long NetMinor { get; set; }

    public long TaxMinor { get; set; }

    /// <summary>Total de la línea, con impuesto.</summary>
    public long TotalMinor { get; set; }

    /// <summary>
    /// Tasa con la que se calculó el precio, congelada: serie, valor en millonésimas y versión.
    /// Nula si el precio era fijo en bolívares.
    /// </summary>
    public string? RateSource { get; init; }

    public long? RateMicros { get; init; }

    public long? RateVersion { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}
