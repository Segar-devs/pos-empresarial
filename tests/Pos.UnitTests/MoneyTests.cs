using Pos.Domain.Common;

namespace Pos.UnitTests;

public class MoneyTests
{
    [Fact]
    public void FromDecimal_escala_a_centimos()
    {
        var m = Money.FromDecimal(12.34m, Currency.USD);
        Assert.Equal(1234, m.Minor);
    }

    [Fact]
    public void FromDecimal_redondea_mitad_hacia_arriba()
    {
        Assert.Equal(1235, Money.FromDecimal(12.345m, Currency.USD).Minor);
        Assert.Equal(1234, Money.FromDecimal(12.344m, Currency.USD).Minor);
    }

    [Fact]
    public void Sumar_monedas_distintas_falla()
    {
        var usd = new Money(100, Currency.USD);
        var ves = new Money(100, Currency.VES);

        var ex = Assert.Throws<InvalidOperationException>(() => usd.Add(ves));
        Assert.Contains("monedas distintas", ex.Message);
    }

    [Fact]
    public void Multiplicar_por_cantidad_decimal()
    {
        // 1,350 kg a 10,00 USD/kg = 13,50 USD
        var unitario = new Money(1000, Currency.USD);
        var total = unitario.Multiply(1.350m);

        Assert.Equal(1350, total.Minor);
    }

    [Fact]
    public void Multiplicar_redondea_a_la_unidad_minima()
    {
        // 3 x 0,335 = 1,005 -> 1,01
        var precio = new Money(34, Currency.USD); // 0,34
        Assert.Equal(102, precio.Multiply(3).Minor);
    }

    [Theory]
    [InlineData(1234, RoundingRule.Cent, 1234)]
    [InlineData(1234, RoundingRule.Dime, 1230)]
    [InlineData(1236, RoundingRule.Dime, 1240)]
    [InlineData(1234, RoundingRule.Bolivar, 1200)]
    [InlineData(1260, RoundingRule.Bolivar, 1300)]
    [InlineData(1201, RoundingRule.UpDime, 1210)]
    [InlineData(1201, RoundingRule.UpBolivar, 1300)]
    [InlineData(1200, RoundingRule.UpBolivar, 1200)]
    public void Reglas_de_redondeo_de_gondola(long minor, RoundingRule rule, long expected)
    {
        var m = new Money(minor, Currency.VES);
        Assert.Equal(expected, m.Round(rule).Minor);
    }

    [Fact]
    public void Redondeo_respeta_negativos()
    {
        var m = new Money(-1234, Currency.VES);
        Assert.Equal(-1200, m.Round(RoundingRule.Bolivar).Minor);
    }

    [Fact]
    public void Igualdad_incluye_la_moneda()
    {
        Assert.Equal(new Money(100, Currency.USD), new Money(100, Currency.USD));
        Assert.NotEqual(new Money(100, Currency.USD), new Money(100, Currency.VES));
    }
}

public class QuantityTests
{
    [Fact]
    public void Decimal_a_milesimas()
    {
        Assert.Equal(1350, Quantity.FromDecimal(1.350m).Milli);
        Assert.Equal(1.350m, Quantity.FromDecimal(1.350m).ToDecimal());
    }

    [Fact]
    public void Suma_de_cantidades()
    {
        var a = Quantity.FromDecimal(1.350m);
        var b = Quantity.FromDecimal(0.650m);

        Assert.Equal(2000, a.Add(b).Milli);
        Assert.True(a.Add(b).IsPositive);
    }

    [Fact]
    public void Negativo_para_devoluciones()
    {
        var q = Quantity.FromDecimal(2m);
        Assert.Equal(-2000, q.Negate().Milli);
        Assert.True(q.Negate().IsNegative);
    }
}
