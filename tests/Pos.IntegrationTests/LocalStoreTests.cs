using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Sqlite;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;

namespace Pos.IntegrationTests;

/// <summary>
/// Verifica que el almacén local del POS Agent hace lo que el diseño offline exige:
/// WAL activo, un solo archivo, eventos recuperables tras reabrir y clave de idempotencia real.
/// </summary>
public sealed class LocalStoreTests : IDisposable
{
    private readonly string _dbPath =
        Path.Combine(Path.GetTempPath(), $"pos-agent-{Guid.NewGuid():N}.db");

    private DbContextOptions<LocalDbContext> Options =>
        new DbContextOptionsBuilder<LocalDbContext>()
            .UseLocalSqlite(_dbPath)
            .Options;

    [Fact]
    public async Task El_evento_sobrevive_al_cierre_de_la_aplicacion()
    {
        // Simula: la caja registra una venta y Electron se cierra de golpe.
        await using (var db = new LocalDbContext(Options))
        {
            await db.Database.EnsureCreatedAsync();
            db.Outbox.Add(NuevoEvento(sequence: 1));
            await db.SaveChangesAsync();
        }

        // Al reabrir, el evento sigue pendiente de sincronizar.
        await using (var db = new LocalDbContext(Options))
        {
            var evt = await db.Outbox.SingleAsync();
            Assert.Equal(1, evt.Sequence);
            Assert.Equal(OutboxStatus.Pending, evt.Status);
            Assert.Equal("SaleRegistered", evt.Type);
        }
    }

    [Fact]
    public async Task Reenviar_el_mismo_evento_no_duplica()
    {
        var eventId = Guid.CreateVersion7();

        await using var db = new LocalDbContext(Options);
        await db.Database.EnsureCreatedAsync();

        db.Outbox.Add(NuevoEvento(sequence: 1, eventId: eventId));
        await db.SaveChangesAsync();

        // Mismo EventId otra vez → la clave primaria lo impide.
        db.ChangeTracker.Clear();
        db.Outbox.Add(NuevoEvento(sequence: 2, eventId: eventId));
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task La_secuencia_por_terminal_es_unica()
    {
        await using var db = new LocalDbContext(Options);
        await db.Database.EnsureCreatedAsync();

        db.Outbox.Add(NuevoEvento(sequence: 7));
        await db.SaveChangesAsync();

        db.Outbox.Add(NuevoEvento(sequence: 7));
        await Assert.ThrowsAnyAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task WAL_activo_y_foreign_keys_encendidas()
    {
        await using var db = new LocalDbContext(Options);
        await db.Database.EnsureCreatedAsync();

        Assert.Equal("wal", (await ScalarAsync(db, "PRAGMA journal_mode;"))?.ToLowerInvariant());
        Assert.Equal("1", await ScalarAsync(db, "PRAGMA foreign_keys;"));
    }

    [Fact]
    public async Task Las_fechas_viajan_como_enteros_ordenables()
    {
        await using var db = new LocalDbContext(Options);
        await db.Database.EnsureCreatedAsync();

        var ahora = DateTimeOffset.UtcNow;
        db.Outbox.Add(NuevoEvento(sequence: 1, occurredAt: ahora));
        await db.SaveChangesAsync();

        // La columna debe ser INTEGER, no TEXT: así ordena bien en SQL.
        var tipo = await ScalarAsync(
            db,
            "SELECT type FROM pragma_table_info('outbox_event') WHERE name = 'OccurredAtLocal';");

        Assert.Equal("INTEGER", tipo);
    }

    private static OutboxMessage NuevoEvento(long sequence, Guid? eventId = null, DateTimeOffset? occurredAt = null) => new()
    {
        EventId = eventId ?? Guid.CreateVersion7(),
        Sequence = sequence,
        Type = "SaleRegistered",
        AggregateId = $"S-{sequence}",
        SchemaVersion = 1,
        Payload = """{"total":"125.50"}""",
        OccurredAtLocal = occurredAt ?? DateTimeOffset.UtcNow,
        Status = OutboxStatus.Pending,
    };

    private static async Task<string?> ScalarAsync(LocalDbContext db, string sql)
    {
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync();

        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    public void Dispose()
    {
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var path = _dbPath + suffix;
            if (File.Exists(path))
            {
                try
                {
                    File.Delete(path);
                }
                catch (IOException)
                {
                    // El archivo queda para el siguiente ciclo de limpieza.
                }
            }
        }
    }
}
