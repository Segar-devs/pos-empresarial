using Pos.Hardware.Scale;

namespace Pos.UnitTests;

public class ScaleParserTests
{
    [Theory]
    [InlineData("7.5", "kg", 7500)]
    [InlineData("7,5", "kg", 7500)]
    [InlineData("0.250", "kg", 250)]
    [InlineData(" 12.000 kg", "kg", 12000)]
    [InlineData("250", "g", 250)]
    [InlineData("ST,GS,+  3.125kg", "kg", 3125)]
    public void Lee_el_peso_y_lo_pasa_a_gramos(string line, string unit, long expected)
    {
        Assert.Equal(expected, ScaleParser.Parse(line, unit));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("estable")]
    [InlineData(null)]
    public void Descarta_lineas_sin_numero(string? line)
    {
        Assert.Null(ScaleParser.Parse(line, "kg"));
    }

    [Fact]
    public void Rechaza_un_peso_absurdamente_grande()
    {
        // 900 kg en una báscula de mostrador es un error de lectura, no una venta.
        Assert.Null(ScaleParser.Parse("900", "kg"));
    }

    [Fact]
    public void Rechaza_el_cero()
    {
        Assert.Null(ScaleParser.Parse("0", "kg"));
    }

    [Fact]
    public async Task La_bascula_simulada_devuelve_el_peso_fijado()
    {
        var scale = new ScaleService(new ScaleOptions { Kind = ScaleKind.Simulated });

        scale.Simulate(6250);

        Assert.Equal(6250, await scale.ReadAsync(CancellationToken.None));
    }

    [Fact]
    public async Task La_bascula_simulada_sin_peso_avisa()
    {
        var scale = new ScaleService(new ScaleOptions { Kind = ScaleKind.Simulated });

        var error = await Assert.ThrowsAsync<ScaleException>(
            () => scale.ReadAsync(CancellationToken.None));

        Assert.Contains("no tiene peso", error.Message);
    }

    [Fact]
    public void Simular_un_peso_solo_vale_en_la_bascula_simulada()
    {
        var scale = new ScaleService(new ScaleOptions { Kind = ScaleKind.None });

        Assert.Throws<ScaleException>(() => scale.Simulate(1000));
    }

    [Fact]
    public void Simular_rechaza_pesos_fuera_de_rango()
    {
        var scale = new ScaleService(new ScaleOptions { Kind = ScaleKind.Simulated });

        Assert.Throws<ScaleException>(() => scale.Simulate(0));
        Assert.Throws<ScaleException>(() => scale.Simulate(500_001));
    }
}
