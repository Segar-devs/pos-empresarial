using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Cash;
using Pos.Infrastructure.Sqlite.Payments;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Reports;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.IntegrationTests;

/// <summary>
/// Cantidades, descuentos y devoluciones: lo que el mostrador corrige después de armar la venta.
/// </summary>
public sealed class DiscountAndReturnTests : IDisposable
{
    private const string Terminal = "T-AJUSTES";
    private static readonly CashierRef Caja = new(null, "Prueba");

    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;

    public DiscountAndReturnTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        PaymentMethodSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        new CashService(_db, TimeProvider.System)
            .OpenAsync(Terminal, new CashierRef(null, "Prueba"), 0)
            .GetAwaiter()
            .GetResult();
    }

    [Fact]
    public async Task Cambiar_la_cantidad_recalcula_la_linea()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);

        cart = await carts.SetQuantityAsync(Terminal, cart.Lines[0].Id, 3000, CancellationToken.None);

        Assert.Equal(3000, cart.Lines[0].QuantityMilli);
        Assert.Equal(30000, cart.Lines[0].TotalMinor);
        Assert.Equal(30000, cart.Lines.Sum(x => x.TotalMinor));
    }

    [Fact]
    public async Task Una_cantidad_cero_se_rechaza()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            carts.SetQuantityAsync(Terminal, cart.Lines[0].Id, 0, CancellationToken.None));
    }

    [Fact]
    public async Task El_descuento_de_la_linea_baja_el_total()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);

        // 10 % de 100,00 = 10,00 menos.
        cart = await carts.SetLineDiscountAsync(Terminal, cart.Lines[0].Id, 1000, CancellationToken.None);

        Assert.Equal(1000, cart.Lines[0].DiscountMinor);
        Assert.Equal(9000, cart.Lines[0].TotalMinor);
    }

    [Fact]
    public async Task El_descuento_general_reemplaza_el_de_cada_linea()
    {
        var carts = CrearCarrito();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 5000, "Dos", CancellationToken.None);

        var cart = await carts.SetCartDiscountAsync(Terminal, 500, CancellationToken.None);

        Assert.All(cart.Lines, line => Assert.Equal(500, line.DiscountBasisPoints));
        Assert.Equal(15000, cart.Lines.Sum(x => x.TotalMinor) + cart.Lines.Sum(x => x.DiscountMinor));
        Assert.Equal(750, cart.Lines.Sum(x => x.DiscountMinor));
    }

    [Fact]
    public async Task Un_descuento_mayor_al_100_se_rechaza()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            carts.SetLineDiscountAsync(Terminal, cart.Lines[0].Id, 10_001, CancellationToken.None));
    }

    [Fact]
    public async Task El_cobro_copia_las_lineas_a_la_venta()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);
        cart = await carts.SetQuantityAsync(Terminal, cart.Lines[0].Id, 2000, CancellationToken.None);
        cart = await carts.SetLineDiscountAsync(Terminal, cart.Lines[0].Id, 1000, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(18000)], CancellationToken.None);

        var line = await _db.SaleLines.SingleAsync(x => x.SaleId == sale.Id);

        Assert.Equal(2000, line.QuantityMilli);
        Assert.Equal(2000, line.DiscountMinor);
        Assert.Equal(18000, line.TotalMinor);
        Assert.Equal(18000, sale.TotalMinor);
    }

    [Fact]
    public async Task Una_devolucion_parcial_descuenta_solo_lo_devuelto()
    {
        var sale = await VentaConDosUnidadesAsync();

        var returns = CrearDevoluciones();
        var result = await returns.ReturnAsync(
            Terminal,
            sale.Id,
            Caja,
            null,
            [new ReturnRequestLine(sale.Lines.Single().Id, 1000)],
            "Cambio de talla",
            CancellationToken.None);

        Assert.Equal(SaleKind.Return, result.Kind);
        Assert.Equal(sale.Id, result.OriginalSaleId);
        Assert.Equal(9000, result.TotalMinor);

        var movement = await _db.CashMovements
            .Where(x => x.Kind == CashMovementKind.Return)
            .SingleAsync();

        Assert.Equal(-9000, movement.AmountMinor);

        var returned = await _db.SaleLines.SingleAsync(x => x.SaleId == result.Id);

        Assert.Equal(sale.Lines.Single().Id, returned.OriginalSaleLineId);
        Assert.Equal(1000, returned.QuantityMilli);
    }

    [Fact]
    public async Task No_se_puede_devolver_mas_de_lo_vendido()
    {
        var sale = await VentaConDosUnidadesAsync();
        var returns = CrearDevoluciones();

        await returns.ReturnAsync(
            Terminal,
            sale.Id,
            Caja,
            null,
            [new ReturnRequestLine(sale.Lines.Single().Id, 1000)],
            null,
            CancellationToken.None);

        // Queda una unidad: devolver dos no se puede.
        var ex = await Assert.ThrowsAsync<ReturnQuantityException>(() =>
            returns.ReturnAsync(
                Terminal,
                sale.Id,
                Caja,
                null,
                [new ReturnRequestLine(sale.Lines.Single().Id, 2000)],
                null,
                CancellationToken.None));

        Assert.Contains("solo quedan", ex.Message);
    }

    [Fact]
    public async Task Una_devolucion_genera_su_evento_de_sincronizacion()
    {
        var sale = await VentaConDosUnidadesAsync();
        var returns = CrearDevoluciones();

        var result = await returns.ReturnAsync(
            Terminal,
            sale.Id,
            Caja,
            null,
            [new ReturnRequestLine(sale.Lines.Single().Id, 2000)],
            null,
            CancellationToken.None);

        var events = await _db.Outbox.ToListAsync();

        Assert.Contains(events, x => x.Type == "SaleRegistered");
        Assert.Contains(events, x => x.Type == "SaleReturned" && x.AggregateId == result.Id.ToString());
    }

    [Fact]
    public async Task Una_venta_con_cien_por_ciento_de_descuento_se_cobra_sin_pagos()
    {
        var carts = CrearCarrito();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Cortesía", CancellationToken.None);
        await carts.SetCartDiscountAsync(Terminal, 10_000, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [], CancellationToken.None);

        Assert.Equal(0, sale.TotalMinor);
        Assert.Empty(await _db.SalePayments.Where(x => x.SaleId == sale.Id).ToListAsync());
        Assert.Empty(await _db.CashMovements.Where(x => x.Kind == CashMovementKind.Sale).ToListAsync());
    }

    [Fact]
    public async Task Una_cantidad_desmedida_se_rechaza()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            carts.SetQuantityAsync(Terminal, cart.Lines[0].Id, CartService.MaxQuantityMilli + 1, CancellationToken.None));
    }

    [Fact]
    public async Task El_ticket_conserva_la_tasa_de_la_venta_al_reimprimir()
    {
        var settings = new SettingsService(_db, TimeProvider.System);

        await settings.SetRateAsync(RateSource.BcvUsd, 40m, CancellationToken.None);

        var carts = CrearCarrito();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);
        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(10000)], CancellationToken.None);

        // El BCV publica otra tasa después de la venta.
        await settings.SetRateAsync(RateSource.BcvUsd, 50m, CancellationToken.None);

        var ticket = await new TicketService(_db, settings).BuildAsync(sale.Id, CancellationToken.None);

        Assert.Equal(40m, ticket.UsdRate);
        Assert.Equal(250, ticket.ReferenceUsdMinor);
        Assert.Contains(ticket.Rates!, x => x.Source == "BcvUsd" && x.Rate == 40m);
        Assert.Equal(1, sale.UsdRateVersion);
    }

    [Fact]
    public async Task El_reporte_del_dia_resta_las_devoluciones()
    {
        var sale = await VentaConDosUnidadesAsync();
        var returns = CrearDevoluciones();

        await returns.ReturnAsync(
            Terminal,
            sale.Id,
            Caja,
            null,
            [new ReturnRequestLine(sale.Lines.Single().Id, 1000)],
            null,
            CancellationToken.None);

        var report = await new ReportService(_db).DayAsync(DateOnly.FromDateTime(DateTime.Now), CancellationToken.None);

        Assert.Equal(1, report.SalesCount);
        Assert.Equal(1, report.ReturnsCount);
        Assert.Equal(9000, report.ReturnsTotalMinor);
        Assert.Equal(9000, report.TotalMinor);
        Assert.Equal(9000, report.ByMethod.Single().TotalMinor);
    }

    [Fact]
    public async Task El_ticket_de_una_devolucion_apunta_a_la_venta_original()
    {
        var sale = await VentaConDosUnidadesAsync();
        var returns = CrearDevoluciones();

        var result = await returns.ReturnAsync(
            Terminal,
            sale.Id,
            Caja,
            null,
            [new ReturnRequestLine(sale.Lines.Single().Id, 1000)],
            "Producto dañado",
            CancellationToken.None);

        var tickets = new TicketService(_db, new SettingsService(_db, TimeProvider.System));
        var ticket = await tickets.BuildAsync(result.Id, CancellationToken.None);

        Assert.True(ticket.IsReturn);
        Assert.Equal(sale.Id, ticket.OriginalSaleId);
        Assert.Equal("Producto dañado", ticket.ReturnReason);
        Assert.Single(ticket.Lines);
        Assert.Equal(9000, ticket.TotalMinor);
    }

    [Fact]
    public async Task El_historial_muestra_cuanto_queda_por_devolver()
    {
        var sale = await VentaConDosUnidadesAsync();
        var returns = CrearDevoluciones();

        await returns.ReturnAsync(
            Terminal,
            sale.Id,
            Caja,
            null,
            [new ReturnRequestLine(sale.Lines.Single().Id, 1000)],
            null,
            CancellationToken.None);

        var detail = await new SalesQueryService(_db).GetAsync(Terminal, sale.Id, CancellationToken.None);

        Assert.Equal(9000, detail.Sale.ReturnedTotalMinor);
        Assert.Equal(1000, detail.Lines.Single().ReturnedQuantityMilli);
        Assert.Single(detail.Payments);
    }

    /// <summary>Venta de dos unidades de 100,00 con 10 % de descuento: total 180,00.</summary>
    private async Task<Sale> VentaConDosUnidadesAsync()
    {
        var carts = CrearCarrito();
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 10000, "Uno", CancellationToken.None);
        cart = await carts.SetQuantityAsync(Terminal, cart.Lines[0].Id, 2000, CancellationToken.None);
        await carts.SetLineDiscountAsync(Terminal, cart.Lines[0].Id, 1000, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(18000)], CancellationToken.None);

        return await _db.Sales
            .Include(x => x.Lines)
            .SingleAsync(x => x.Id == sale.Id);
    }

    private async Task<PaymentRequest> EfectivoAsync(long minor)
    {
        var cash = await _db.PaymentMethods.SingleAsync(x => x.Code == "cash_ves");
        return new PaymentRequest(cash.Id, minor, null);
    }

    private CartService CrearCarrito() => new(
        _db,
        new SaleRecorder(_db, TimeProvider.System),
        new SettingsService(_db, TimeProvider.System),
        TimeProvider.System);

    private ReturnService CrearDevoluciones() =>
        new(_db, new SaleRecorder(_db, TimeProvider.System), TimeProvider.System);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
