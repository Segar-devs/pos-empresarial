using System.Net;
using Pos.LocalAgent;
using Pos.LocalAgent.Sync;

namespace Pos.UnitTests;

public class ChaosHandlerTests
{
    private sealed class RespuestaOk : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    [Fact]
    public async Task Sin_configuracion_no_interfiere()
    {
        var inner = new RespuestaOk();
        var handler = new ChaosHandler(new AgentOptions()) { InnerHandler = inner };

        using var client = new HttpClient(handler);
        var response = await client.GetAsync("http://localhost/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, inner.Calls);
    }

    [Fact]
    public async Task Con_fallo_total_siempre_lanza()
    {
        var handler = new ChaosHandler(new AgentOptions { ChaosFailureRate = 1 })
        {
            InnerHandler = new RespuestaOk(),
        };

        using var client = new HttpClient(handler);

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetAsync("http://localhost/health"));
    }

    [Fact]
    public async Task Una_tasa_parcial_deja_pasar_algunas_llamadas()
    {
        var inner = new RespuestaOk();
        var handler = new ChaosHandler(new AgentOptions { ChaosFailureRate = 0.5 }) { InnerHandler = inner };

        using var client = new HttpClient(handler);

        var exitos = 0;

        for (var i = 0; i < 40; i++)
        {
            try
            {
                await client.GetAsync("http://localhost/health");
                exitos++;
            }
            catch (HttpRequestException)
            {
                // fallo simulado
            }
        }

        Assert.InRange(exitos, 1, 39);
    }

    [Fact]
    public async Task La_latencia_configurada_se_aplica()
    {
        var handler = new ChaosHandler(new AgentOptions { ChaosLatencyMs = 60 })
        {
            InnerHandler = new RespuestaOk(),
        };

        using var client = new HttpClient(handler);

        var inicio = DateTime.UtcNow;
        await client.GetAsync("http://localhost/health");
        var transcurrido = DateTime.UtcNow - inicio;

        Assert.True(transcurrido >= TimeSpan.FromMilliseconds(50), $"Fue {transcurrido.TotalMilliseconds} ms");
    }
}
