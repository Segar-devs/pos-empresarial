using Pos.Domain.Common;

namespace Pos.Domain.Settings;

/// <summary>Origen del precio de una presentación.</summary>
public enum PriceMode
{
    /// <summary>Precio fijo en bolívares. No se mueve con la tasa.</summary>
    FixedVes = 0,

    /// <summary>Precio de referencia en dólares; se cobra en Bs a la tasa BCV USD.</summary>
    FromUsd = 1,

    /// <summary>Precio de referencia en euros; se cobra en Bs a la tasa BCV EUR.</summary>
    FromEur = 2,
}

/// <summary>Series de tasa que maneja el negocio.</summary>
public enum RateSource
{
    BcvUsd = 1,
    BcvEur = 2,
    Manual = 3,
}

/// <summary>
/// En qué moneda se muestra el monto al cliente. El cobro sigue siendo en bolívares; esto solo
/// decide qué se destaca en pantalla y qué referencia lleva el ticket.
/// </summary>
public enum DisplayCurrency
{
    /// <summary>Solo bolívares.</summary>
    Ves = 0,

    /// <summary>Dólares como monto principal, con los bolívares de referencia.</summary>
    Usd = 1,

    /// <summary>Bolívares como monto principal y el equivalente en dólares debajo.</summary>
    Both = 2,
}

/// <summary>
/// Tasa vigente de una divisa. Se versiona: la venta congela la que usó.
/// </summary>
public sealed class ExchangeRate
{
    public Guid Id { get; init; }

    public RateSource Source { get; init; }

    /// <summary>Bolívares por una unidad de la divisa.</summary>
    public decimal Rate { get; set; }

    public DateTimeOffset EffectiveFrom { get; set; }

    /// <summary>Creciente por serie. Sirve para saber qué tasa usó una venta.</summary>
    public long Version { get; set; }
}

/// <summary>Valor y versión de una tasa, tal como se congelan al vender.</summary>
public sealed record RateQuote(decimal Rate, long Version);

/// <summary>Datos del negocio. Fila única.</summary>
public sealed class BusinessSettings
{
    public const int SingletonId = 1;

    public int Id { get; init; } = SingletonId;

    public string Name { get; set; } = "Mi Negocio";

    /// <summary>RIF u otro documento fiscal.</summary>
    public string? TaxId { get; set; }

    public string? Address { get; set; }

    public string? Phone { get; set; }

    /// <summary>Si el precio de góndola ya incluye impuesto.</summary>
    public bool PricesIncludeTax { get; set; } = true;

    /// <summary>Redondeo del precio en bolívares, en unidades mínimas: 1, 10 o 100.</summary>
    public int RoundingMinor { get; set; } = 10;

    /// <summary>Cómo se muestra el monto en la pantalla del cliente.</summary>
    public DisplayCurrency DisplayCurrency { get; set; } = DisplayCurrency.Both;

    /// <summary>Cómo se muestran los importes en el carrito del cajero.</summary>
    public DisplayCurrency CartCurrency { get; set; } = DisplayCurrency.Both;

    public string? TicketFooter { get; set; }

    /// <summary>Se marca cuando el asistente de primer arranque terminó.</summary>
    public bool SetupCompleted { get; set; }
}
