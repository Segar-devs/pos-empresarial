using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Cash;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.IntegrationTests;

/// <summary>
/// Turno de caja: el efectivo esperado se deriva de los movimientos, nunca se escribe a mano.
/// </summary>
public sealed class CashShiftTests : IDisposable
{
    private const string Terminal = "T-CASH";
    private static readonly CashierRef Ana = new(null, "Ana");

    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly CashService _cash;

    public CashShiftTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();

        _cash = new CashService(_db, TimeProvider.System);
    }

    [Fact]
    public async Task Abrir_turno_registra_el_fondo_y_solo_permite_uno()
    {
        var session = await _cash.OpenAsync(Terminal, Ana, 10000, CancellationToken.None);

        Assert.Equal(CashSessionStatus.Open, session.Status);
        Assert.Equal(10000, session.OpeningFloatMinor);
        Assert.Equal(10000, session.ExpectedCashMinor);

        await Assert.ThrowsAsync<ShiftAlreadyOpenException>(() =>
            _cash.OpenAsync(Terminal, Ana, 5000, CancellationToken.None));
    }

    [Fact]
    public async Task Las_ventas_en_efectivo_aumentan_lo_esperado()
    {
        var session = await _cash.OpenAsync(Terminal, Ana, 10000, CancellationToken.None);

        db_AddSale(session.Id, neto: 3500);
        db_AddSale(session.Id, neto: 1500);

        await _db.SaveChangesAsync();

        var actualizado = await _cash.GetOpenAsync(Terminal, CancellationToken.None);

        Assert.NotNull(actualizado);
        Assert.Equal(5000, actualizado!.CashSalesMinor);
        Assert.Equal(15000, actualizado.ExpectedCashMinor);
    }

    [Fact]
    public async Task Los_retiros_bajan_lo_esperado_y_las_entradas_lo_suben()
    {
        await _cash.OpenAsync(Terminal, Ana, 10000, CancellationToken.None);

        await _cash.RegisterMovementAsync(Terminal, Ana, CashMovementKind.Withdrawal, 3000, "Compra de bolsas", CancellationToken.None);
        await _cash.RegisterMovementAsync(Terminal, Ana, CashMovementKind.Deposit, 2000, "Cambio", CancellationToken.None);

        var session = await _cash.GetOpenAsync(Terminal, CancellationToken.None);

        Assert.NotNull(session);
        Assert.Equal(3000, session!.WithdrawalsMinor);
        Assert.Equal(2000, session.DepositsMinor);
        Assert.Equal(9000, session.ExpectedCashMinor);
    }

    [Fact]
    public async Task Cerrar_calcula_la_diferencia_contra_lo_esperado()
    {
        var session = await _cash.OpenAsync(Terminal, Ana, 10000, CancellationToken.None);
        db_AddSale(session.Id, neto: 5000);
        await _db.SaveChangesAsync();

        // Debería haber 15.000 y se cuentan 14.500: faltante de 500.
        var cerrado = await _cash.CloseAsync(Terminal, Ana, 14500, "Faltó un billete", CancellationToken.None);

        Assert.Equal(CashSessionStatus.Closed, cerrado.Status);
        Assert.Equal(15000, cerrado.ExpectedCashMinor);
        Assert.Equal(14500, cerrado.CountedMinor);
        Assert.Equal(-500, cerrado.DifferenceMinor);
        Assert.Equal("Ana", cerrado.ClosedByName);

        Assert.Null(await _cash.GetOpenAsync(Terminal, CancellationToken.None));
    }

    [Fact]
    public async Task Un_cierre_cuadrado_no_tiene_diferencia()
    {
        var session = await _cash.OpenAsync(Terminal, Ana, 10000, CancellationToken.None);
        db_AddSale(session.Id, neto: 2500);
        await _db.SaveChangesAsync();

        var cerrado = await _cash.CloseAsync(Terminal, Ana, 12500, null, CancellationToken.None);

        Assert.Equal(0, cerrado.DifferenceMinor);
    }

    [Fact]
    public async Task No_se_puede_cerrar_sin_turno()
    {
        await Assert.ThrowsAsync<ShiftNotOpenException>(() =>
            _cash.CloseAsync(Terminal, Ana, 1000, null, CancellationToken.None));
    }

    [Fact]
    public async Task Importes_invalidos_se_rechazan()
    {
        await Assert.ThrowsAsync<CashAmountInvalidException>(() =>
            _cash.OpenAsync(Terminal, Ana, -1, CancellationToken.None));

        await _cash.OpenAsync(Terminal, Ana, 0, CancellationToken.None);

        await Assert.ThrowsAsync<CashAmountInvalidException>(() =>
            _cash.RegisterMovementAsync(Terminal, Ana, CashMovementKind.Withdrawal, 0, null, CancellationToken.None));
    }

    [Fact]
    public async Task Solo_se_registran_retiros_o_entradas()
    {
        await _cash.OpenAsync(Terminal, Ana, 0, CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            _cash.RegisterMovementAsync(Terminal, Ana, CashMovementKind.Sale, 100, null, CancellationToken.None));
    }

    private void db_AddSale(Guid sessionId, long neto) =>
        _db.CashMovements.Add(new CashMovement
        {
            Id = Guid.CreateVersion7(),
            SessionId = sessionId,
            Kind = CashMovementKind.Sale,
            AmountMinor = neto,
            UserName = "Ana",
            CreatedAt = DateTimeOffset.UtcNow,
        });

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
