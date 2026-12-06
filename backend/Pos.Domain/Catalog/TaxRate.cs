namespace Pos.Domain.Catalog;

/// <summary>Tasa de impuesto aplicable a un producto.</summary>
/// <remarks>
/// <see cref="Rate"/> es una fracción: 0,16 equivale a 16 %. Se guarda como decimal para no
/// perder precisión y se congela en cada línea de venta: un cambio posterior no altera
/// tickets anteriores.
/// </remarks>
public sealed class TaxRate
{
    public Guid Id { get; init; }

    public required string Name { get; set; }

    /// <summary>Fracción del impuesto. Se edita desde Ajustes y arrastra a todos sus productos.</summary>
    public decimal Rate { get; set; }

    public bool IsDefault { get; init; }

    public bool IsExempt => Rate == 0m;
}
