namespace Pos.LocalAgent.Sync;

/// <summary>
/// Inyector de fallos de red para probar el agente contra un servidor que responde mal.
/// </summary>
/// <remarks>
/// Solo se activa si <see cref="AgentOptions.ChaosFailureRate"/> o
/// <see cref="AgentOptions.ChaosLatencyMs"/> tienen valor, así que en producción es un paso
/// transparente. Simula lo que el arnés de caos haría con un proxy, sin montar un proxy.
/// </remarks>
public sealed class ChaosHandler(AgentOptions options) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        if (options.ChaosLatencyMs > 0)
        {
            await Task.Delay(options.ChaosLatencyMs, cancellationToken).ConfigureAwait(false);
        }

        if (options.ChaosFailureRate > 0 &&
            Random.Shared.NextDouble() < options.ChaosFailureRate)
        {
            throw new HttpRequestException("caos: fallo de red simulado");
        }

        return await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
    }
}
