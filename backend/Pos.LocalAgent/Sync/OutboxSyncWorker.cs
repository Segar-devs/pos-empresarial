namespace Pos.LocalAgent.Sync;

/// <summary>Bucle de sincronización del POS Agent. Corre aunque Electron esté cerrado.</summary>
public sealed class OutboxSyncWorker(
    IServiceScopeFactory scopeFactory,
    AgentOptions options,
    AgentRuntimeState state,
    ILogger<OutboxSyncWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        logger.LogInformation(
            "Sincronizador iniciado: terminal {TerminalId} → {CentralUrl}",
            options.TerminalId,
            options.CentralUrl);

        while (!stoppingToken.IsCancellationRequested)
        {
            var outcome = SyncOutcome.NothingToDo;

            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var service = scope.ServiceProvider.GetRequiredService<OutboxSyncService>();

                state.LastAttemptAt = DateTimeOffset.UtcNow;
                outcome = await service.SyncOnceAsync(stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "Error inesperado en el ciclo de sincronización");
                state.LastError = ex.Message;
            }

            // Si quedan eventos, se sigue de inmediato. Si no, se espera el siguiente ciclo.
            var delay = outcome is SyncOutcome.Pushed or SyncOutcome.PoisonFound or SyncOutcome.TerminalRegistered
                ? TimeSpan.FromMilliseconds(200)
                : TimeSpan.FromSeconds(options.SyncIntervalSeconds);

            try
            {
                await Task.Delay(delay, stoppingToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }
    }
}
