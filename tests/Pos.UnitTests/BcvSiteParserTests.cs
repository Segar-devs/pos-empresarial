using Pos.Infrastructure.Sqlite.Rates;

namespace Pos.UnitTests;

/// <summary>
/// Lectura de las tasas del sitio del BCV. El HTML de abajo es un recorte del real: si el BCV
/// cambia la maquetación, esta prueba lo detecta antes que una caja cobre mal.
/// </summary>
public sealed class BcvSiteParserTests
{
    private const string Html = """
        <section id="block-views-tipo-cambio-oficial-del-bcv-block">
          <div class="view-content">
            <div id="dolar" class="col-sm-12 col-xs-12 ">
              <div class="field-content">
                <div class="row recuadrotsmc">
                  <div class="col-sm-6 col-xs-6">
                    <span style="display: inline; margin-left: 15px;"> USD</span>
                  </div>
                  <div class="col-sm-6 col-xs-6 centrado textp" style="padding-top:2px; font-weight: bold;">
                    <strong class="strong-tb">914,02180000</strong>
                  </div>
                </div>
              </div>
            </div>
            <div id="euro" class="col-sm-12 col-xs-12 ">
              <div class="field-content">
                <div class="row recuadrotsmc">
                  <div class="col-sm-6 col-xs-6"><span> EUR </span></div>
                  <div class="col-sm-6 col-xs-6 centrado textp"><strong class="strong-tb"> 1.010,56078251</strong></div>
                </div>
              </div>
            </div>
            <div id="yuan" class="col-sm-12 col-xs-12">
              <div class="col-sm-6 col-xs-6 centrado textp"><strong class="strong-tb"> 137,02448092</strong></div>
            </div>
            <div class="pull-right dinpro center">
              Fecha Valor:
              <span property="dc:date" datatype="xsd:dateTime" content="2026-11-16T00:00:00-04:00" class="date-display-single">Lunes, 16 Noviembre 2026</span>
            </div>
          </div>
        </section>
        """;

    [Fact]
    public void Lee_el_dolar_del_sitio()
    {
        var rates = BcvSiteParser.Parse(Html);

        Assert.Equal(914.0218m, rates.Usd);
    }

    [Fact]
    public void Lee_el_euro_con_punto_de_miles_y_coma_decimal()
    {
        var rates = BcvSiteParser.Parse(Html);

        Assert.Equal(1010.56078251m, rates.Eur);
    }

    [Fact]
    public void Lee_la_fecha_valor_que_declara_el_bcv()
    {
        var rates = BcvSiteParser.Parse(Html);

        Assert.Equal(new DateOnly(2026, 11, 16), rates.ValidityDate);
    }

    [Fact]
    public void No_confunde_el_yuan_con_el_euro()
    {
        var rates = BcvSiteParser.Parse(Html);

        Assert.NotEqual(137.02448092m, rates.Eur);
    }

    [Fact]
    public void Si_falta_una_divisa_la_otra_sigue_leyendose()
    {
        const string soloDolar = """<div id="dolar"><strong class="strong-tb">36,5432</strong></div>""";

        var rates = BcvSiteParser.Parse(soloDolar);

        Assert.Equal(36.5432m, rates.Usd);
        Assert.Null(rates.Eur);
    }

    [Fact]
    public void Una_pagina_en_mantenimiento_no_devuelve_tasas()
    {
        var rates = BcvSiteParser.Parse("<html><body>Sitio en mantenimiento</body></html>");

        Assert.Null(rates.Usd);
        Assert.Null(rates.Eur);
        Assert.False(rates.HasAny);
    }

    [Fact]
    public void Tolera_html_vacio()
    {
        Assert.False(BcvSiteParser.Parse(null).HasAny);
        Assert.False(BcvSiteParser.Parse(string.Empty).HasAny);
    }

    [Theory]
    [InlineData("914,02180000", "914.0218")]
    [InlineData("1.010,56078251", "1010.56078251")]
    [InlineData(" 36,50 ", "36.5")]
    [InlineData("1.010", "1010")]
    public void Convierte_los_formatos_del_bcv(string texto, string esperado)
    {
        Assert.Equal(
            decimal.Parse(esperado, System.Globalization.CultureInfo.InvariantCulture),
            BcvSiteParser.ToDecimal(texto));
    }

    [Theory]
    [InlineData("")]
    [InlineData("—")]
    [InlineData("N/D")]
    public void Un_valor_ilegible_es_nulo(string texto)
    {
        Assert.Null(BcvSiteParser.ToDecimal(texto));
    }
}
