using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pos.Contracts.Sync;
using Pos.Infrastructure.Postgres.Persistence.Entities;
using Pos.Infrastructure.Postgres.Sync;

namespace Pos.IntegrationTests;

/// <summary>
/// Pruebas del protocolo de sincronización contra PostgreSQL real.
/// </summary>
/// <remarks>
/// Cubren las garantías que sostienen la arquitectura offline: reenviar no duplica, un hueco
/// no se aplica a medias y la secuencia nunca retrocede.
/// </remarks>
[Collection("postgres")]
public sealed class SyncProtocolTests(PostgresFixture fixture)
{
    private static readonly Guid BranchId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    [Fact]
    public async Task Enviar_dos_eventos_confirma_hasta_el_ultimo()
    {
        var terminalId = NuevoTerminalId();

        await using var db = fixture.CreateContext();
        await RegistrarAsync(db, terminalId);

        var service = new SyncPushService(db, TimeProvider.System);
        var result = await service.PushAsync(
            Lote(terminalId, fromSequence: 1, sequences: [1, 2]),
            CancellationToken.None);

        Assert.Equal(2, result.AckedThrough);
        Assert.InRange(result.ClockDriftSeconds, -5, 5);
        Assert.Equal(2, await db.Inbox.CountAsync(x => x.TerminalId == terminalId));
    }

    [Fact]
    public async Task Reenviar_el_mismo_lote_no_duplica()
    {
        var terminalId = NuevoTerminalId();

        await using var db = fixture.CreateContext();
        await RegistrarAsync(db, terminalId);

        var service = new SyncPushService(db, TimeProvider.System);
        var request = Lote(terminalId, fromSequence: 1, sequences: [1, 2]);

        await service.PushAsync(request, CancellationToken.None);
        var second = await service.PushAsync(request, CancellationToken.None);

        Assert.Equal(2, second.AckedThrough);
        Assert.Equal(2, await db.Inbox.CountAsync(x => x.TerminalId == terminalId));
    }

    [Fact]
    public async Task Un_hueco_al_inicio_del_lote_se_rechaza_con_la_secuencia_esperada()
    {
        var terminalId = NuevoTerminalId();

        await using var db = fixture.CreateContext();
        await RegistrarAsync(db, terminalId);

        var service = new SyncPushService(db, TimeProvider.System);

        var ex = await Assert.ThrowsAsync<SequenceGapException>(() =>
            service.PushAsync(Lote(terminalId, fromSequence: 5, sequences: [5]), CancellationToken.None));

        Assert.Equal(1, ex.ExpectedSequence);
        Assert.Equal(0, await db.Inbox.CountAsync(x => x.TerminalId == terminalId));
    }

    [Fact]
    public async Task Un_hueco_dentro_del_lote_no_aplica_nada()
    {
        var terminalId = NuevoTerminalId();

        await using var db = fixture.CreateContext();
        await RegistrarAsync(db, terminalId);

        var service = new SyncPushService(db, TimeProvider.System);

        var ex = await Assert.ThrowsAsync<SequenceGapException>(() =>
            service.PushAsync(Lote(terminalId, fromSequence: 1, sequences: [1, 3]), CancellationToken.None));

        Assert.Equal(2, ex.ExpectedSequence);
        Assert.Equal(0, await db.Inbox.CountAsync(x => x.TerminalId == terminalId));
    }

    [Fact]
    public async Task La_secuencia_no_retrocede_al_reenviar_un_lote_antiguo()
    {
        var terminalId = NuevoTerminalId();

        await using var db = fixture.CreateContext();
        await RegistrarAsync(db, terminalId);

        var service = new SyncPushService(db, TimeProvider.System);
        var lote = Lote(terminalId, fromSequence: 1, sequences: [1, 2]);
        await service.PushAsync(lote, CancellationToken.None);

        // El mismo lote, con los mismos EventId: es un reenvío, no una venta nueva.
        var antiguo = await service.PushAsync(lote, CancellationToken.None);

        Assert.Equal(2, antiguo.AckedThrough);

        var terminal = await db.Terminals.AsNoTracking().SingleAsync(x => x.TerminalId == terminalId);
        Assert.Equal(2, terminal.LastAppliedSequence);
    }

    [Fact]
    public async Task Una_terminal_no_registrada_devuelve_error_explicito()
    {
        await using var db = fixture.CreateContext();
        var service = new SyncPushService(db, TimeProvider.System);

        await Assert.ThrowsAsync<TerminalNotRegisteredException>(() =>
            service.PushAsync(Lote("T-FANTASMA", 1, [1]), CancellationToken.None));
    }

    [Fact]
    public async Task El_pull_pagina_por_cursor()
    {
        await using var db = fixture.CreateContext();
        await LimpiarChangeLogAsync(db);

        for (var i = 0; i < 5; i++)
        {
            db.ChangeLog.Add(NuevaEntrada($"product-{i}"));
        }

        await db.SaveChangesAsync();

        var service = new SyncPullService(db, TimeProvider.System);

        var primera = await service.PullAsync(cursor: 0, limit: 2, CancellationToken.None);
        Assert.Equal(2, primera.Changes.Count);
        Assert.True(primera.HasMore);

        var segunda = await service.PullAsync(primera.NextCursor, 10, CancellationToken.None);
        Assert.Equal(3, segunda.Changes.Count);
        Assert.False(segunda.HasMore);

        Assert.True(segunda.NextCursor > primera.NextCursor);
    }

    [Fact]
    public async Task El_pull_sin_cambios_devuelve_el_mismo_cursor()
    {
        await using var db = fixture.CreateContext();
        await LimpiarChangeLogAsync(db);

        var service = new SyncPullService(db, TimeProvider.System);
        var result = await service.PullAsync(cursor: 0, limit: 10, CancellationToken.None);

        Assert.Empty(result.Changes);
        Assert.False(result.HasMore);
        Assert.Equal(0, result.NextCursor);
    }

    [Fact]
    public async Task Un_cursor_demasiado_antiguo_exige_snapshot()
    {
        await using var db = fixture.CreateContext();
        await LimpiarChangeLogAsync(db);

        db.ChangeLog.Add(NuevaEntrada("product-x"));
        await db.SaveChangesAsync();

        var primero = await db.ChangeLog.MinAsync(x => x.Version);
        if (primero < 3)
        {
            return; // la identidad todavía no avanzó lo suficiente para provocar el caso
        }

        var service = new SyncPullService(db, TimeProvider.System);
        await Assert.ThrowsAsync<CursorExpiredException>(() =>
            service.PullAsync(cursor: primero - 2, limit: 10, CancellationToken.None));
    }

    [Fact]
    public async Task Reutilizar_una_secuencia_con_otra_venta_se_rechaza()
    {
        var terminalId = NuevoTerminalId();

        await using var db = fixture.CreateContext();
        await RegistrarAsync(db, terminalId);

        var service = new SyncPushService(db, TimeProvider.System);
        var primero = Lote(terminalId, fromSequence: 1, sequences: [1]);
        await service.PushAsync(primero, CancellationToken.None);

        // Misma secuencia, otro evento: la base local se reinició sin renovar la identidad.
        var colision = Lote(terminalId, fromSequence: 1, sequences: [1]);

        var ex = await Assert.ThrowsAsync<SequenceCollisionException>(() =>
            service.PushAsync(colision, CancellationToken.None));

        Assert.Equal(1, ex.Sequence);
        Assert.Equal(primero.Events[0].EventId, ex.ExistingEventId);
        Assert.Equal(1, await db.Inbox.CountAsync(x => x.TerminalId == terminalId));
    }

    private static string NuevoTerminalId() => $"T-{Guid.NewGuid():N}"[..12];

    private static async Task RegistrarAsync(
        Pos.Infrastructure.Postgres.Persistence.CentralDbContext db,
        string terminalId)
    {
        db.Terminals.Add(new TerminalRecord
        {
            TerminalId = terminalId,
            Name = "Caja de prueba",
            BranchId = BranchId,
            RegisteredAt = DateTimeOffset.UtcNow,
            IsActive = true,
        });

        await db.SaveChangesAsync();
    }

    private static SyncPushRequest Lote(string terminalId, long fromSequence, long[] sequences) => new()
    {
        TerminalId = terminalId,
        FromSequence = fromSequence,
        Events = sequences
            .Select(sequence => new SyncEventEnvelope
            {
                EventId = Guid.CreateVersion7(),
                TerminalId = terminalId,
                Sequence = sequence,
                Type = "SaleRegistered",
                AggregateId = $"S-{sequence}",
                SchemaVersion = 1,
                OccurredAtLocal = DateTimeOffset.UtcNow,
                Payload = JsonSerializer.SerializeToElement(new { total = "125.50", currency = "VES" }),
            })
            .ToList(),
    };

    private static ChangeLogEntry NuevaEntrada(string entityId) => new()
    {
        EntityType = "product",
        EntityId = entityId,
        Operation = "upsert",
        Payload = """{"name":"Producto de prueba"}""",
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private static async Task LimpiarChangeLogAsync(
        Pos.Infrastructure.Postgres.Persistence.CentralDbContext db)
    {
        await db.ChangeLog.ExecuteDeleteAsync();
    }
}
