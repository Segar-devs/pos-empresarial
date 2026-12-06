using Pos.Domain.Common;

namespace Pos.Domain.Sales;

/// <summary>Desglose de una línea: base imponible, impuesto, total y descuento aplicado.</summary>
public readonly record struct LinePricing(long NetMinor, long TaxMinor, long TotalMinor, long DiscountMinor = 0);

/// <summary>
/// Cálculo de importes de una línea de venta.
/// </summary>
/// <remarks>
/// <para>
/// Es el único lugar donde se aplica el impuesto y el descuento. El cliente nunca lo replica:
/// pide el carrito y muestra lo que el agente calculó.
/// </para>
/// <para>
/// El descuento se aplica <b>sobre el bruto de la línea</b> (precio × cantidad) y el impuesto se
/// calcula sobre lo que queda. Descontar después del impuesto haría que el IVA impreso no cuadre
/// con la base, que es exactamente lo que revisa un fiscalizador.
/// </para>
/// <para>
/// El impuesto se calcula <b>por línea</b> y se redondea a la unidad mínima con
/// <see cref="MidpointRounding.AwayFromZero"/>. Definirlo al total produciría diferencias de un
/// céntimo frente al ticket impreso, que es la clase de discrepancia que un contador encuentra.
/// </para>
/// </remarks>
public static class Pricing
{
    /// <summary>100 % en puntos base: un descuento nunca puede pasar del total de la línea.</summary>
    public const int FullDiscountBasisPoints = 10_000;

    public static LinePricing Compute(
        Money unitPrice,
        Quantity quantity,
        decimal taxRate,
        bool pricesIncludeTax,
        int discountBasisPoints = 0)
    {
        if (taxRate < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(taxRate), "La tasa no puede ser negativa.");
        }

        if (discountBasisPoints is < 0 or > FullDiscountBasisPoints)
        {
            throw new ArgumentOutOfRangeException(
                nameof(discountBasisPoints),
                "El descuento debe estar entre 0 y 100 %.");
        }

        var gross = unitPrice.Multiply(quantity.ToDecimal());

        var discount = discountBasisPoints == 0
            ? 0L
            : (long)decimal.Round(
                gross.Minor * (discountBasisPoints / (decimal)FullDiscountBasisPoints),
                0,
                MidpointRounding.AwayFromZero);

        var charged = gross.Minor - discount;

        if (pricesIncludeTax)
        {
            if (charged == 0 || taxRate == 0m)
            {
                return new LinePricing(charged, 0, charged, discount);
            }

            var net = (long)decimal.Round(charged / (1m + taxRate), 0, MidpointRounding.AwayFromZero);

            return new LinePricing(net, charged - net, charged, discount);
        }

        var tax = (long)decimal.Round(charged * taxRate, 0, MidpointRounding.AwayFromZero);

        return new LinePricing(charged, tax, charged + tax, discount);
    }
}
