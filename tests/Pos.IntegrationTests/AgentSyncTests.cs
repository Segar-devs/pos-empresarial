using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Pos.Contracts.Sync;
using Pos.Contracts.Sync.Events;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.LocalAgent;
using Pos.LocalAgent.Sync;

namespace Pos.IntegrationTests;

/// <summary>
/// Comportamiento del agente cuando el servidor está disponible y cuando no.
/// </summary>
public sealed class AgentSyncTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly AgentOptions _options = new() { TerminalId = "T-TEST", BatchSize = 100 };
    private readonly AgentRuntimeState _state = new();
    private readonly FakeCentral _central = new();

    public AgentSyncTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
    }

    [Fact]
    public async Task Registrar_venta_escribe_venta_y_evento_en_la_misma_operacion()
    {
        var recorder = new SaleRecorder(_db, TimeProvider.System);

        var sale = await recorder.RecordAsync("T-TEST", new Money(12550, Currency.VES), Pago(12550), new CashierRef(null, "Ana"));
        await recorder.RecordAsync("T-TEST", new Money(4000, Currency.USD), Pago(4000), new CashierRef(null, null));

        Assert.Equal(2, await _db.Sales.CountAsync());
        Assert.Equal(2, await _db.Outbox.CountAsync());

        var primero = await _db.Outbox.OrderBy(x => x.Sequence).FirstAsync();
        Assert.Equal(1, primero.Sequence);
        Assert.Equal(SyncEventTypes.SaleRegistered, primero.Type);
        Assert.Equal(sale.Id.ToString(), primero.AggregateId);
        Assert.Equal(OutboxStatus.Pending, primero.Status);

        var segundo = await _db.Outbox.OrderBy(x => x.Sequence).Skip(1).FirstAsync();
        Assert.Equal(2, segundo.Sequence);
    }

    [Fact]
    public async Task Sincronizar_marca_enviados_y_actualiza_el_estado()
    {
        var recorder = new SaleRecorder(_db, TimeProvider.System);
        await recorder.RecordAsync("T-TEST", new Money(1000, Currency.VES), Pago(1000), new CashierRef(null, null));
        await recorder.RecordAsync("T-TEST", new Money(2000, Currency.VES), Pago(2000), new CashierRef(null, null));

        var service = CrearServicio();
        var outcome = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.Pushed, outcome);

        _db.ChangeTracker.Clear();
        Assert.All(await _db.Outbox.ToListAsync(), x => Assert.Equal(OutboxStatus.Sent, x.Status));

        var state = await _db.SyncState.SingleAsync();
        Assert.Equal(2, state.LastAckedSequence);
        Assert.NotNull(state.LastSyncAt);
        Assert.True(_state.IsOnline);
    }

    [Fact]
    public async Task Sin_conexion_no_se_pierde_ningun_evento()
    {
        var recorder = new SaleRecorder(_db, TimeProvider.System);
        await recorder.RecordAsync("T-TEST", new Money(1000, Currency.VES), Pago(1000), new CashierRef(null, null));

        _central.Override = PushAttempt.Network("connection refused");

        var service = CrearServicio();
        var outcome = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.Failed, outcome);
        Assert.Equal("connection refused", _state.LastError);

        _db.ChangeTracker.Clear();
        var message = await _db.Outbox.SingleAsync();

        Assert.Equal(OutboxStatus.Pending, message.Status);
        Assert.Equal(1, message.Attempts);
        Assert.NotNull(message.NextAttemptAt);
        Assert.True(message.NextAttemptAt > DateTimeOffset.UtcNow.AddSeconds(1));
    }

    [Fact]
    public async Task No_reintenta_antes_de_que_venza_el_backoff()
    {
        var recorder = new SaleRecorder(_db, TimeProvider.System);
        await recorder.RecordAsync("T-TEST", new Money(1000, Currency.VES), Pago(1000), new CashierRef(null, null));

        _central.Override = PushAttempt.Network("timeout");

        var service = CrearServicio();
        await service.SyncOnceAsync(CancellationToken.None);

        _central.Override = null;
        var segundoIntento = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.NothingToDo, segundoIntento);
        Assert.Single(_central.Pushes);
    }

    [Fact]
    public async Task Un_evento_corrupto_se_convierte_en_tombstone_y_no_bloquea_la_cola()
    {
        _db.Outbox.Add(new OutboxMessage
        {
            EventId = Guid.CreateVersion7(),
            Sequence = 1,
            Type = SyncEventTypes.SaleRegistered,
            AggregateId = "S-corrupta",
            SchemaVersion = 1,
            Payload = "{ esto no es json",
            OccurredAtLocal = DateTimeOffset.UtcNow,
            Status = OutboxStatus.Pending,
        });

        await _db.SaveChangesAsync();

        var service = CrearServicio();
        var outcome = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.PoisonFound, outcome);
        Assert.Empty(_central.Pushes);

        _db.ChangeTracker.Clear();
        var mensaje = await _db.Outbox.SingleAsync();

        Assert.Equal(SyncEventTypes.EventCorrupted, mensaje.Type);
        Assert.Equal(OutboxStatus.Pending, mensaje.Status);

        // El payload sustituido es JSON válido y conserva la trazabilidad.
        using var document = JsonDocument.Parse(mensaje.Payload);
        Assert.Equal("payload_invalido", document.RootElement.GetProperty("reason").GetString());
        Assert.Equal(SyncEventTypes.SaleRegistered, document.RootElement.GetProperty("originalType").GetString());

        // En el siguiente ciclo sale normalmente y la secuencia no queda vacía.
        var segundo = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.Pushed, segundo);
        Assert.Equal(1, _central.Pushes.Single().FromSequence);
    }

    [Fact]
    public async Task Si_la_terminal_no_esta_registrada_se_da_de_alta_sola()
    {
        var recorder = new SaleRecorder(_db, TimeProvider.System);
        await recorder.RecordAsync("T-TEST", new Money(1000, Currency.VES), Pago(1000), new CashierRef(null, null));

        _central.Override = PushAttempt.NotRegistered();

        var service = CrearServicio();
        var outcome = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.TerminalRegistered, outcome);
        Assert.Equal(1, _central.RegisterCalls);
    }

    [Fact]
    public async Task Una_colision_de_secuencia_exige_intervencion_y_no_descarta_ventas()
    {
        var recorder = new SaleRecorder(_db, TimeProvider.System);
        await recorder.RecordAsync("T-TEST", new Money(1000, Currency.VES), Pago(1000), new CashierRef(null, null));

        _central.Override = PushAttempt.Collision(1);

        var service = CrearServicio();
        var outcome = await service.SyncOnceAsync(CancellationToken.None);

        Assert.Equal(SyncOutcome.Failed, outcome);
        Assert.True(_state.RequiresAttention);

        _db.ChangeTracker.Clear();
        var mensaje = await _db.Outbox.SingleAsync();

        Assert.Equal(OutboxStatus.Pending, mensaje.Status);
        Assert.Contains("secuencia_reutilizada", mensaje.LastError);
    }

    private static IReadOnlyList<PaymentIntent> Pago(long minor) =>
        [new PaymentIntent(Guid.NewGuid(), "cash_ves", "Efectivo Bs", minor, 0, Currency.VES, null)];

    private OutboxSyncService CrearServicio() => new(_db,
        _central,
        _options,
        _state,
        TimeProvider.System,
        NullLogger<OutboxSyncService>.Instance);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class FakeCentral : ICentralApiClient
    {
        public PushAttempt? Override { get; set; }

        public List<SyncPushRequest> Pushes { get; } = [];

        public int RegisterCalls { get; private set; }

        public Task<PushAttempt> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
        {
            Pushes.Add(request);

            if (Override is not null)
            {
                return Task.FromResult(Override);
            }

            var acked = request.Events.Count == 0
                ? request.FromSequence - 1
                : request.Events.Max(x => x.Sequence);

            return Task.FromResult(PushAttempt.Ok(new SyncPushResult
            {
                AckedThrough = acked,
                Rejected = [],
                ServerTime = DateTimeOffset.UtcNow,
                ClockDriftSeconds = 0,
            }));
        }

        public Task<bool> RegisterAsync(RegisterTerminalRequest request, CancellationToken cancellationToken)
        {
            RegisterCalls++;
            return Task.FromResult(true);
        }

        public bool Reachable { get; set; } = true;

        public Task<bool> PingAsync(CancellationToken cancellationToken) => Task.FromResult(Reachable);
    }
}
