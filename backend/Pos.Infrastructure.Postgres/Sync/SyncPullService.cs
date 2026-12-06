using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pos.Contracts.Sync;
using Pos.Infrastructure.Postgres.Persistence;

namespace Pos.Infrastructure.Postgres.Sync;

/// <summary>
/// Entrega a la terminal los cambios maestros posteriores a su cursor.
/// </summary>
/// <remarks>
/// Es la mitad <c>pull</c> de la sincronización. SignalR solo avisa que hay cambios; los datos
/// viajan siempre por aquí, para que una caída del socket no pierda nada.
/// </remarks>
public sealed class SyncPullService(CentralDbContext db, TimeProvider clock)
{
    private const int MaxLimit = 1000;

    public async Task<SyncPullResult> PullAsync(long cursor, int limit, CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, MaxLimit);
        var serverNow = clock.GetUtcNow();

        var firstAvailable = await db.ChangeLog
            .OrderBy(x => x.Version)
            .Select(x => (long?)x.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (firstAvailable is null)
        {
            return new SyncPullResult
            {
                NextCursor = cursor,
                HasMore = false,
                Changes = [],
                ServerTime = serverNow,
            };
        }

        // El cursor quedó por detrás de lo que el servidor conserva: hace falta snapshot.
        if (cursor > 0 && cursor < firstAvailable.Value - 1)
        {
            throw new CursorExpiredException(firstAvailable.Value);
        }

        var rows = await db.ChangeLog
            .Where(x => x.Version > cursor)
            .OrderBy(x => x.Version)
            .Take(limit + 1)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var page = rows.Count > limit ? rows[..limit] : rows;

        var changes = page
            .Select(row => new SyncChange
            {
                Version = row.Version,
                EntityType = row.EntityType,
                EntityId = row.EntityId,
                Operation = row.Operation,
                Payload = JsonSerializer.Deserialize<JsonElement>(row.Payload),
                CreatedAt = row.CreatedAt,
            })
            .ToList();

        return new SyncPullResult
        {
            NextCursor = changes.Count > 0 ? changes[^1].Version : cursor,
            HasMore = rows.Count > limit,
            Changes = changes,
            ServerTime = serverNow,
        };
    }
}
