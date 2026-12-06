using Pos.Domain.Common;
using Pos.Domain.Sales;

namespace Pos.UnitTests;

public class DiscountPricingTests
{
    [Fact]
    public void Un_diez_por_ciento_baja_la_base_y_el_total()
    {
        var pricing = Pricing.Compute(
            new Money(10000, Currency.VES),
            new Quantity(1000),
            0m,
            pricesIncludeTax: false,
            discountBasisPoints: 1000);

        Assert.Equal(1000, pricing.DiscountMinor);
        Assert.Equal(9000, pricing.NetMinor);
        Assert.Equal(0, pricing.TaxMinor);
        Assert.Equal(9000, pricing.TotalMinor);
    }

    [Fact]
    public void Con_iva_incluido_el_descuento_baja_el_bruto_y_el_impuesto()
    {
        // 116,00 con IVA incluido: 10 % menos deja 104,40, de los cuales 90,00 son base.
        var pricing = Pricing.Compute(
            new Money(11600, Currency.VES),
            new Quantity(1000),
            0.16m,
            pricesIncludeTax: true,
            discountBasisPoints: 1000);

        Assert.Equal(1160, pricing.DiscountMinor);
        Assert.Equal(9000, pricing.NetMinor);
        Assert.Equal(1440, pricing.TaxMinor);
        Assert.Equal(10440, pricing.TotalMinor);
    }

    [Fact]
    public void Con_iva_agregado_el_impuesto_se_calcula_sobre_lo_descontado()
    {
        // 100,00 + IVA, 10 % menos: base 90,00, IVA 14,40, total 104,40.
        var pricing = Pricing.Compute(
            new Money(10000, Currency.VES),
            new Quantity(1000),
            0.16m,
            pricesIncludeTax: false,
            discountBasisPoints: 1000);

        Assert.Equal(9000, pricing.NetMinor);
        Assert.Equal(1440, pricing.TaxMinor);
        Assert.Equal(10440, pricing.TotalMinor);
    }

    [Fact]
    public void Un_descuento_del_cien_por_ciento_deja_la_linea_en_cero()
    {
        var pricing = Pricing.Compute(
            new Money(5000, Currency.VES),
            new Quantity(2000),
            0.16m,
            pricesIncludeTax: false,
            discountBasisPoints: Pricing.FullDiscountBasisPoints);

        Assert.Equal(10000, pricing.DiscountMinor);
        Assert.Equal(0, pricing.NetMinor);
        Assert.Equal(0, pricing.TaxMinor);
        Assert.Equal(0, pricing.TotalMinor);
    }

    [Fact]
    public void Sin_descuento_el_calculo_es_el_de_siempre()
    {
        var pricing = Pricing.Compute(
            new Money(10000, Currency.VES),
            new Quantity(1000),
            0.16m,
            pricesIncludeTax: false);

        Assert.Equal(0, pricing.DiscountMinor);
        Assert.Equal(11600, pricing.TotalMinor);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(10_001)]
    public void Un_descuento_fuera_de_rango_se_rechaza(int basisPoints)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            Pricing.Compute(
                new Money(10000, Currency.VES),
                new Quantity(1000),
                0m,
                pricesIncludeTax: false,
                discountBasisPoints: basisPoints));
    }
}
