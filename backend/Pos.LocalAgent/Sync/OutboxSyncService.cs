using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pos.Contracts.Sync;
using Pos.Contracts.Sync.Events;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;

namespace Pos.LocalAgent.Sync;

public enum SyncOutcome
{
    NothingToDo = 0,
    Pushed = 1,
    TerminalRegistered = 2,
    PoisonFound = 3,
    Failed = 4,
}

/// <summary>
/// Toma los eventos pendientes del Outbox y los envía al servidor central.
/// </summary>
/// <remarks>
/// <para>
/// Nunca borra un evento antes de que el servidor lo confirme. Reenviar es seguro: la clave de
/// idempotencia del servidor lo absorbe.
/// </para>
/// <para>
/// Un payload corrupto se marca <see cref="OutboxStatus.Failed"/> y se saca de la cola: un
/// evento envenenado no puede impedir que la caja siga sincronizando.
/// </para>
/// </remarks>
public sealed class OutboxSyncService(
    LocalDbContext db,
    ICentralApiClient api,
    AgentOptions options,
    AgentRuntimeState state,
    TimeProvider clock,
    ILogger<OutboxSyncService> logger)
{
    public async Task<SyncOutcome> SyncOnceAsync(CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();

        var pending = await db.Outbox
            .Where(x => x.Status == OutboxStatus.Pending)
            .Where(x => x.NextAttemptAt == null || x.NextAttemptAt <= now)
            .OrderBy(x => x.Sequence)
            .Take(options.BatchSize)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (pending.Count == 0)
        {
            // Sin eventos no hay push: se sondea para que el indicador de conexión no mienta.
            var reachable = await api.PingAsync(cancellationToken).ConfigureAwait(false);

            state.LastAttemptAt = now;

            if (reachable)
            {
                state.LastSuccessfulSyncAt = now;
                state.OfflineSince = null;
                state.LastError = null;
            }
            else
            {
                state.OfflineSince ??= now;
                state.LastError = "sin_conexion";
            }

            return SyncOutcome.NothingToDo;
        }

        var corruptos = pending.Where(x => !PayloadValido(x.Payload)).ToList();
        if (corruptos.Count > 0)
        {
            foreach (var message in corruptos)
            {
                // Un evento no puede desaparecer: el servidor exige continuidad de secuencia.
                // Se sustituye por un evento válido que declara la corrupción, y así la cola
                // avanza sin dejar un hueco imposible de reconciliar.
                var tipoOriginal = message.Type;

                message.Type = SyncEventTypes.EventCorrupted;
                message.Payload = JsonSerializer.Serialize(new
                {
                    originalEventId = message.EventId,
                    originalType = tipoOriginal,
                    originalAggregateId = message.AggregateId,
                    reason = "payload_invalido",
                });
                message.LastError = "payload_invalido";
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            logger.LogError(
                "{Count} eventos corruptos sustituidos por tombstones; reintentando de inmediato",
                corruptos.Count);

            return SyncOutcome.PoisonFound;
        }

        var request = new SyncPushRequest
        {
            TerminalId = options.TerminalId,
            FromSequence = pending[0].Sequence,
            Events = pending.Select(ToEnvelope).ToList(),
        };

        var attempt = await api.PushAsync(request, cancellationToken).ConfigureAwait(false);

        if (attempt.Failure == PushFailureKind.TerminalNotRegistered)
        {
            var registered = await api
                .RegisterAsync(
                    new RegisterTerminalRequest
                    {
                        TerminalId = options.TerminalId,
                        Name = options.Name,
                        BranchId = options.BranchId,
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (registered)
            {
                logger.LogInformation("Terminal {TerminalId} registrada en el servidor central", options.TerminalId);
                return SyncOutcome.TerminalRegistered;
            }
        }

        if (attempt.Failure == PushFailureKind.SequenceCollision)
        {
            // La terminal reutilizó números: sus ventas nuevas no se pueden identificar.
            // No se descarta nada y no se reintenta en cada ciclo; requiere intervención.
            state.RequiresAttention = true;
            state.LastError = attempt.Error;
            state.OfflineSince ??= now;

            foreach (var message in pending)
            {
                message.LastError = attempt.Error;
                message.NextAttemptAt = now.AddMinutes(5);
            }

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            logger.LogCritical(
                "Secuencia reutilizada en la terminal {TerminalId}. Hay que reaprovisionarla: " +
                "se reinició la base local sin renovar la identidad.",
                options.TerminalId);

            return SyncOutcome.Failed;
        }

        if (!attempt.Succeeded)
        {
            return await RegistrarFalloAsync(pending, attempt, now, cancellationToken).ConfigureAwait(false);
        }

        var result = attempt.Result!;
        var ackedThrough = result.AckedThrough;

        foreach (var message in pending.Where(x => x.Sequence <= ackedThrough))
        {
            message.Status = OutboxStatus.Sent;
            message.LastError = null;
        }

        foreach (var rejection in result.Rejected)
        {
            logger.LogWarning(
                "Evento {Sequence} aceptado con observación: {Reason}",
                rejection.Sequence,
                rejection.Reason);
        }

        await ActualizarEstadoAsync(ackedThrough, result.ClockDriftSeconds, now, cancellationToken)
            .ConfigureAwait(false);

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        state.LastSuccessfulSyncAt = now;
        state.OfflineSince = null;
        state.LastError = null;
        state.RequiresAttention = false;

        logger.LogInformation(
            "Sincronizados {Count} eventos, confirmado hasta {Acked}",
            pending.Count(x => x.Sequence <= ackedThrough),
            ackedThrough);

        return SyncOutcome.Pushed;
    }

    private async Task<SyncOutcome> RegistrarFalloAsync(
        List<OutboxMessage> pending,
        PushAttempt attempt,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        foreach (var message in pending)
        {
            message.Attempts++;
            message.LastError = Truncar(attempt.Error, 2000);
            message.NextAttemptAt = now.Add(Backoff(message.Attempts));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        state.LastError = attempt.Error;
        state.OfflineSince ??= now;

        if (attempt.Failure == PushFailureKind.SequenceGap)
        {
            // No debería ocurrir: la secuencia se asigna dentro de la transacción local.
            logger.LogCritical(
                "Hueco de secuencia: el servidor espera {Expected}. Revisar la base de la terminal.",
                attempt.ExpectedSequence);
        }
        else
        {
            logger.LogWarning("Sin conexión con el servidor central: {Error}", attempt.Error);
        }

        return SyncOutcome.Failed;
    }

    private async Task ActualizarEstadoAsync(
        long ackedThrough,
        int clockDriftSeconds,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var syncState = await db.SyncState
            .FirstOrDefaultAsync(x => x.Id == SyncStateRecord.SingletonId, cancellationToken)
            .ConfigureAwait(false);

        if (syncState is null)
        {
            syncState = new SyncStateRecord { Id = SyncStateRecord.SingletonId };
            db.SyncState.Add(syncState);
        }

        syncState.LastAckedSequence = Math.Max(syncState.LastAckedSequence, ackedThrough);
        syncState.LastSyncAt = now;
        syncState.ClockDriftSeconds = clockDriftSeconds;
    }

    private SyncEventEnvelope ToEnvelope(OutboxMessage message) => new()
    {
        EventId = message.EventId,
        TerminalId = options.TerminalId,
        Sequence = message.Sequence,
        Type = message.Type,
        AggregateId = message.AggregateId,
        SchemaVersion = message.SchemaVersion,
        OccurredAtLocal = message.OccurredAtLocal,
        Payload = JsonSerializer.Deserialize<JsonElement>(message.Payload),
    };

    private static bool PayloadValido(string payload)
    {
        try
        {
            using var _ = JsonDocument.Parse(payload);
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static TimeSpan Backoff(int attempts)
    {
        var seconds = Math.Min(60, Math.Pow(2, Math.Min(attempts, 6)));
        var jitter = Random.Shared.NextDouble() * 0.5;

        return TimeSpan.FromSeconds(seconds + jitter);
    }

    private static string? Truncar(string? value, int max) =>
        value is null || value.Length <= max ? value : value[..max];
}
