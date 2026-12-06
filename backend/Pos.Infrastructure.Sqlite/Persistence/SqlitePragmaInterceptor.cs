using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Pos.Infrastructure.Sqlite.Persistence;

/// <summary>
/// Aplica los PRAGMA de integridad cada vez que se abre la conexión local.
/// </summary>
/// <remarks>
/// <para>
/// WAL permite leer mientras se escribe y sobrevive mejor a cierres abruptos.
/// <c>synchronous=FULL</c> se elige a propósito: en un POS se prioriza no perder una venta ya
/// confirmada por encima del rendimiento de escritura.
/// </para>
/// <para>
/// El agente es el <b>único</b> proceso que abre este archivo. Compartir el SQLite por carpeta
/// de red está prohibido.
/// </para>
/// </remarks>
public sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    private const string Pragmas =
        "PRAGMA journal_mode=WAL;" +
        "PRAGMA synchronous=FULL;" +
        "PRAGMA busy_timeout=5000;" +
        "PRAGMA foreign_keys=ON;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData)
    {
        Apply(connection);
        base.ConnectionOpened(connection, eventData);
    }

    public override async Task ConnectionOpenedAsync(
        DbConnection connection,
        ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        await ApplyAsync(connection, cancellationToken).ConfigureAwait(false);
        await base.ConnectionOpenedAsync(connection, eventData, cancellationToken).ConfigureAwait(false);
    }

    private static void Apply(DbConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = Pragmas;
        command.ExecuteNonQuery();
    }

    private static async Task ApplyAsync(DbConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = Pragmas;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }
}
