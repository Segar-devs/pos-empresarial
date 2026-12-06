using Pos.Infrastructure.Sqlite.Rates;

namespace Pos.LocalAgent.Rates;

/// <summary>
/// Consulta las tasas del BCV cada cierto tiempo y las deja versionadas en la base.
/// </summary>
/// <remarks>
/// <para>
/// Es un servicio de fondo: no atiende al cajero y no puede tumbar la venta. Si el BCV no responde,
/// se registra el error y se sigue cobrando con la última tasa conocida.
/// </para>
/// <para>
/// El primer intento espera unos segundos para no competir con el arranque del agente, y espera a
/// que la instalación esté configurada.
/// </para>
/// </remarks>
public sealed class RateSyncWorker(
    IServiceScopeFactory scopes,
    AgentOptions options,
    ILogger<RateSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!options.Bcv.Enabled)
        {
            logger.LogInformation("Actualización automática de tasas desactivada (Agent:Bcv:Enabled=false).");
            return;
        }

        var minutes = Math.Max(15, options.Bcv.IntervalMinutes);
        var interval = TimeSpan.FromMinutes(minutes);

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken).ConfigureAwait(false);

            using var timer = new PeriodicTimer(interval);

            do
            {
                await SyncOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false));
        }
        catch (OperationCanceledException)
        {
            // Apagado normal del agente.
        }
    }

    private async Task SyncOnceAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var scope = scopes.CreateScope();
            var rates = scope.ServiceProvider.GetRequiredService<RateSyncService>();

            var result = await rates.SyncAsync(cancellationToken).ConfigureAwait(false);

            if (result.Error is { } error)
            {
                logger.LogWarning("No se pudieron leer las tasas del BCV: {Error}", error);
                return;
            }

            if (result.Changed)
            {
                logger.LogInformation(
                    "Tasas actualizadas desde el BCV: USD {Usd} · EUR {Eur} · fecha valor {Date}",
                    result.Usd,
                    result.Eur,
                    result.ValidityDate);
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            // Nunca dejar que una excepción del servicio de fondo detenga el host.
            logger.LogError(ex, "Fallo inesperado actualizando las tasas del BCV.");
        }
    }
}
