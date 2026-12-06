using Pos.Domain.Common;
using Pos.Domain.Sales;

namespace Pos.UnitTests;

public class PricingTests
{
    [Fact]
    public void Con_impuesto_incluido_el_total_es_el_precio_de_gondola()
    {
        // Bs 116,00 con IVA 16 % incluido → base 100,00 + IVA 16,00
        var result = Pricing.Compute(new Money(11600, Currency.VES), Quantity.FromDecimal(1m), 0.16m, pricesIncludeTax: true);

        Assert.Equal(10000, result.NetMinor);
        Assert.Equal(1600, result.TaxMinor);
        Assert.Equal(11600, result.TotalMinor);
    }

    [Fact]
    public void Con_impuesto_excluido_el_impuesto_se_suma_al_total()
    {
        var result = Pricing.Compute(new Money(10000, Currency.VES), Quantity.FromDecimal(1m), 0.16m, pricesIncludeTax: false);

        Assert.Equal(10000, result.NetMinor);
        Assert.Equal(1600, result.TaxMinor);
        Assert.Equal(11600, result.TotalMinor);
    }

    [Fact]
    public void Producto_exento_no_genera_impuesto()
    {
        var result = Pricing.Compute(new Money(4550, Currency.VES), Quantity.FromDecimal(2m), 0m, pricesIncludeTax: true);

        Assert.Equal(9100, result.NetMinor);
        Assert.Equal(0, result.TaxMinor);
        Assert.Equal(9100, result.TotalMinor);
    }

    [Fact]
    public void Venta_por_peso_multiplica_por_la_cantidad_decimal()
    {
        // 1,350 kg a Bs 250,00/kg = Bs 337,50
        var result = Pricing.Compute(new Money(25000, Currency.VES), Quantity.FromDecimal(1.350m), 0.16m, pricesIncludeTax: true);

        Assert.Equal(33750, result.TotalMinor);
        Assert.Equal(29095, result.NetMinor);
        Assert.Equal(4655, result.TaxMinor);
    }

    [Fact]
    public void El_impuesto_se_redondea_a_la_unidad_minima()
    {
        // 33,33 con IVA incluido: base 28,73 + 4,60
        var result = Pricing.Compute(new Money(3333, Currency.VES), Quantity.FromDecimal(1m), 0.16m, pricesIncludeTax: true);

        Assert.Equal(2873, result.NetMinor);
        Assert.Equal(460, result.TaxMinor);
        Assert.Equal(3333, result.TotalMinor);
    }

    [Fact]
    public void La_suma_de_lineas_no_deriva_del_total()
    {
        // Tres líneas iguales: el impuesto se calcula por línea, no sobre la suma.
        var line = Pricing.Compute(new Money(3333, Currency.VES), Quantity.FromDecimal(1m), 0.16m, true);
        var totalImpuesto = line.TaxMinor * 3;

        var sobreLaSuma = Pricing.Compute(new Money(3333 * 3, Currency.VES), Quantity.FromDecimal(1m), 0.16m, true);

        Assert.Equal(1380, totalImpuesto);
        Assert.Equal(1379, sobreLaSuma.TaxMinor);
    }

    [Fact]
    public void Una_tasa_negativa_es_un_error_de_programacion()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Pricing.Compute(new Money(1000, Currency.VES), Quantity.FromDecimal(1m), -0.1m, true));
    }
}
