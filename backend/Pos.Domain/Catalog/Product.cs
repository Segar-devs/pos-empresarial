namespace Pos.Domain.Catalog;

/// <summary>Cómo se vende una presentación.</summary>
public enum SaleUnit
{
    /// <summary>Por unidad: se cobra el precio una vez por cada una.</summary>
    Unit = 0,

    /// <summary>Por peso: el precio es por kilo y la cantidad se ingresa en kilos.</summary>
    Kilogram = 1,
}

/// <summary>
/// Artículo vendible. Las variantes llevan el precio y el código: así una camiseta puede tener
/// tallas sin duplicar el producto, y un producto simple tiene una sola variante.
/// </summary>
public sealed class Product
{
    public Guid Id { get; init; }

    public required string Name { get; set; }

    public Guid? CategoryId { get; set; }

    public Guid TaxRateId { get; set; }

    /// <summary>Si es falso, se vende sin control de existencias (servicios, granel suelto).</summary>
    public bool TracksStock { get; set; } = true;

    public bool IsActive { get; set; } = true;

    public List<ProductVariant> Variants { get; init; } = [];
}

/// <summary>Presentación concreta de un producto: la que se escanea y se cobra.</summary>
public sealed class ProductVariant
{
    public Guid Id { get; init; }

    public Guid ProductId { get; init; }

    /// <summary>Solo cuando el producto tiene más de una presentación: "Talla M", "500 g".</summary>
    public string? Name { get; set; }

    /// <summary>
    /// Código interno opcional. No es el código de barras: lo usa el negocio para buscar o
    /// importar. Puede quedar vacío si la tienda no trabaja con SKU.
    /// </summary>
    public string? Sku { get; set; }

    public string? Barcode { get; set; }

    /// <summary>Precio en unidades mínimas, con su moneda.</summary>
    public long PriceMinor { get; set; }

    /// <summary>Cómo se obtiene el precio: fijo en Bs o derivado de una divisa.</summary>
    public Settings.PriceMode PriceMode { get; set; } = Settings.PriceMode.FixedVes;

    /// <summary>Precio de referencia en la divisa del modo (centavos de USD o EUR).</summary>
    public long ReferenceMinor { get; set; }

    public Common.Currency Currency { get; set; } = Common.Currency.VES;

    /// <summary>Por unidad o por kilo. Con kilo, <see cref="PriceMinor"/> es el precio por kilo.</summary>
    public SaleUnit SaleUnit { get; set; } = SaleUnit.Unit;

    public bool IsActive { get; set; } = true;
}
