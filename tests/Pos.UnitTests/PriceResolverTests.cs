using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Pricing;
using Pos.Domain.Settings;

namespace Pos.UnitTests;

/// <summary>
/// El precio en bolívares de una presentación. Si esto se equivoca, se cobra mal en toda la caja.
/// </summary>
public sealed class PriceResolverTests
{
    private static readonly IReadOnlyDictionary<RateSource, decimal> Tasas =
        new Dictionary<RateSource, decimal>
        {
            [RateSource.BcvUsd] = 36.5432m,
            [RateSource.BcvEur] = 42.1234m,
        };

    private static ProductVariant Variante(PriceMode mode, long priceMinor, long referenceMinor) => new()
    {
        Id = Guid.CreateVersion7(),
        ProductId = Guid.CreateVersion7(),
        Sku = "T-1",
        PriceMinor = priceMinor,
        PriceMode = mode,
        ReferenceMinor = referenceMinor,
        Currency = Currency.VES,
    };

    [Fact]
    public void Un_precio_fijo_en_bolivares_no_se_convierte()
    {
        var precio = PriceResolver.Resolve(Variante(PriceMode.FixedVes, 1250, 0), Tasas, 10);

        Assert.Equal(1250, precio);
    }

    [Fact]
    public void Un_precio_en_dolares_se_convierte_a_la_tasa_bcv_usd()
    {
        // 10,00 USD × 36,5432 = 365,432 Bs → 365,43 con redondeo de 0,10
        var precio = PriceResolver.Resolve(Variante(PriceMode.FromUsd, 0, 1000), Tasas, 10);

        Assert.Equal(36540, precio);
    }

    [Fact]
    public void Un_precio_en_euros_usa_la_tasa_bcv_eur_y_no_la_del_dolar()
    {
        // 2,50 EUR × 42,1234 = 105,3085 Bs → 105,30 con redondeo de 0,10
        var precio = PriceResolver.Resolve(Variante(PriceMode.FromEur, 0, 250), Tasas, 10);

        Assert.Equal(10530, precio);
    }

    [Fact]
    public void Sin_tasa_configurada_se_cobra_el_precio_fijo_como_respaldo()
    {
        var precio = PriceResolver.Resolve(
            Variante(PriceMode.FromUsd, 999, 1000),
            new Dictionary<RateSource, decimal>(),
            10);

        Assert.Equal(999, precio);
    }

    [Fact]
    public void Una_tasa_en_cero_no_divide_ni_cobra_cero()
    {
        var tasas = new Dictionary<RateSource, decimal> { [RateSource.BcvUsd] = 0m };

        var precio = PriceResolver.Resolve(Variante(PriceMode.FromUsd, 500, 1000), tasas, 1);

        Assert.Equal(500, precio);
    }

    [Theory]
    [InlineData(36543, 1, 36543)]
    [InlineData(36543, 10, 36540)]
    [InlineData(36543, 100, 36500)]
    [InlineData(36555, 100, 36600)]
    public void El_redondeo_va_al_multiplo_configurado(long minor, int step, long esperado)
    {
        Assert.Equal(esperado, PriceResolver.Redondear(minor, step));
    }

    [Fact]
    public void El_modo_de_precio_indica_que_tasa_le_corresponde()
    {
        Assert.Equal(RateSource.BcvUsd, PriceResolver.SourceFor(PriceMode.FromUsd));
        Assert.Equal(RateSource.BcvEur, PriceResolver.SourceFor(PriceMode.FromEur));
    }

    [Fact]
    public void Devuelve_la_tasa_aplicada_y_su_version_para_congelarlas()
    {
        var quotes = new Dictionary<RateSource, RateQuote>
        {
            [RateSource.BcvUsd] = new(36.5m, 7),
        };

        var resultado = PriceResolver.ResolveDetailed(
            Variante(PriceMode.FromUsd, 0, 1000),
            quotes,
            10);

        Assert.Equal(36500, resultado.Minor);
        Assert.Equal(RateSource.BcvUsd, resultado.Source);
        Assert.Equal(36.5m, resultado.Rate);
        Assert.Equal(7, resultado.Version);
    }

    [Fact]
    public void Un_precio_fijo_no_tiene_tasa_asociada()
    {
        var resultado = PriceResolver.ResolveDetailed(
            Variante(PriceMode.FixedVes, 1250, 0),
            new Dictionary<RateSource, RateQuote>(),
            10);

        Assert.Equal(1250, resultado.Minor);
        Assert.Null(resultado.Source);
        Assert.Null(resultado.Rate);
        Assert.Null(resultado.Version);
    }
}
