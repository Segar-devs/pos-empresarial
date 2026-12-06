using Microsoft.EntityFrameworkCore;
using Pos.Contracts.Sync;
using Pos.Infrastructure.Postgres.Persistence;
using Pos.Infrastructure.Postgres.Persistence.Entities;

namespace Pos.Infrastructure.Postgres.Sync;

/// <summary>
/// Recibe eventos de una terminal y los registra de forma idempotente.
/// </summary>
/// <remarks>
/// <para>
/// Reglas del protocolo (ver <c>01-diseno-offline.md</c> §8):
/// </para>
/// <list type="bullet">
///   <item>Reenviar el mismo lote no duplica nada: la clave (<c>terminalId</c>, <c>sequence</c>)
///   es única.</item>
///   <item>Un hueco de secuencia devuelve <see cref="SequenceGapException"/> y el servidor no
///   aplica nada.</item>
///   <item>Un evento nunca se rechaza por regla de negocio: la venta ya se cobró. Se acepta y se
///   registra como excepción conciliable.</item>
///   <item>La secuencia avanza siempre, para que un evento problemático no bloquee la cola.</item>
/// </list>
/// </remarks>
public sealed class SyncPushService(CentralDbContext db, TimeProvider clock)
{
    public async Task<SyncPushResult> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var serverNow = clock.GetUtcNow();

        var terminal = await db.Terminals
            .FirstOrDefaultAsync(x => x.TerminalId == request.TerminalId, cancellationToken)
            .ConfigureAwait(false);

        if (terminal is null)
        {
            throw new TerminalNotRegisteredException(request.TerminalId);
        }

        var expected = terminal.LastAppliedSequence + 1;
        if (request.FromSequence > expected)
        {
            // El lote empieza después de lo que el servidor conoce: falta un tramo.
            throw new SequenceGapException(expected, request.FromSequence);
        }

        var ordered = request.Events.OrderBy(x => x.Sequence).ToList();
        if (ordered.Count == 0)
        {
            return new SyncPushResult
            {
                AckedThrough = terminal.LastAppliedSequence,
                Rejected = [],
                ServerTime = serverNow,
                ClockDriftSeconds = terminal.LastClockDriftSeconds,
            };
        }

        // Secuencias ya aplicadas: se distingue un reenvío legítimo de una colisión.
        var from = Math.Min(request.FromSequence, ordered[0].Sequence);
        var applied = await db.Inbox
            .Where(x => x.TerminalId == request.TerminalId && x.Sequence >= from)
            .Select(x => new { x.Sequence, x.EventId })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var appliedMap = applied.ToDictionary(x => x.Sequence, x => x.EventId);
        var rejected = new List<SyncRejection>();
        var acked = terminal.LastAppliedSequence;
        var driftSeconds = terminal.LastClockDriftSeconds;

        foreach (var envelope in ordered)
        {
            if (appliedMap.TryGetValue(envelope.Sequence, out var existingEventId))
            {
                if (existingEventId != envelope.EventId)
                {
                    // Mismo número, venta distinta: aceptarla borraría una venta real.
                    throw new SequenceCollisionException(envelope.Sequence, existingEventId);
                }

                acked = Math.Max(acked, envelope.Sequence);
                continue;
            }

            if (envelope.Sequence != acked + 1)
            {
                // Hueco dentro del propio lote.
                throw new SequenceGapException(acked + 1, envelope.Sequence);
            }

            db.Inbox.Add(new InboxMessage
            {
                Id = Guid.CreateVersion7(),
                TerminalId = envelope.TerminalId,
                Sequence = envelope.Sequence,
                EventId = envelope.EventId,
                Type = envelope.Type,
                AggregateId = envelope.AggregateId,
                SchemaVersion = envelope.SchemaVersion,
                OccurredAtLocal = envelope.OccurredAtLocal,
                ReceivedAt = serverNow,
                Payload = envelope.Payload.GetRawText(),
                Status = InboxStatus.Applied,
            });

            acked = envelope.Sequence;
            driftSeconds = (int)Math.Round((envelope.OccurredAtLocal - serverNow).TotalSeconds);
        }

        terminal.LastAppliedSequence = Math.Max(terminal.LastAppliedSequence, acked);
        terminal.LastSeenAt = serverNow;
        terminal.LastClockDriftSeconds = driftSeconds;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new SyncPushResult
        {
            AckedThrough = terminal.LastAppliedSequence,
            Rejected = rejected,
            ServerTime = serverNow,
            ClockDriftSeconds = driftSeconds,
        };
    }
}
