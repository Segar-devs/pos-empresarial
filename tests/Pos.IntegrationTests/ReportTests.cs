using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Cash;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Payments;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Reports;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.IntegrationTests;

public sealed class ReportTests : IDisposable
{
    private const string Terminal = "T-REP";
    private static readonly CashierRef Ana = new(null, "Ana");

    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly CartService _carts;
    private readonly ReportService _reports;

    public ReportTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        CatalogSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();
        PaymentMethodSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        new CashService(_db, TimeProvider.System)
            .OpenAsync(Terminal, Ana, 0)
            .GetAwaiter()
            .GetResult();

        var recorder = new SaleRecorder(_db, TimeProvider.System);
        _carts = new CartService(_db, recorder, new SettingsService(_db, TimeProvider.System), TimeProvider.System);
        _reports = new ReportService(_db);
    }

    [Fact]
    public async Task El_reporte_del_dia_suma_ventas_y_las_agrupa_por_medio()
    {
        await VenderAsync("AGU-600");
        await VenderAsync("CAF-250");

        var report = await _reports.DayAsync(Hoy(), CancellationToken.None);

        Assert.Equal(2, report.SalesCount);
        Assert.Equal(1200 + 7850, report.TotalMinor);
        Assert.Equal((1200 + 7850) / 2, report.AverageTicketMinor);

        var efectivo = Assert.Single(report.ByMethod);
        Assert.Equal("Efectivo Bs", efectivo.MethodName);
        Assert.Equal(2, efectivo.Count);
    }

    [Fact]
    public async Task El_reporte_agrupa_por_cajero()
    {
        await VenderAsync("AGU-600");
        await VenderAsync("CHO-80G");

        var report = await _reports.DayAsync(Hoy(), CancellationToken.None);

        var ana = Assert.Single(report.ByCashier);
        Assert.Equal("Ana", ana.CashierName);
        Assert.Equal(2, ana.Count);
    }

    [Fact]
    public async Task El_reporte_lista_los_productos_mas_vendidos()
    {
        await VenderAsync("AGU-600");
        await VenderAsync("AGU-600");
        await VenderAsync("CAF-250");

        var report = await _reports.DayAsync(Hoy(), CancellationToken.None);

        Assert.Equal(2, report.TopProducts.Count);
        Assert.Contains(report.TopProducts, x => x.Description.StartsWith("Agua mineral") && x.QuantityMilli == 2000);
        Assert.Equal("Café molido 250 g", report.TopProducts[0].Description);
    }

    [Fact]
    public async Task Un_dia_sin_ventas_devuelve_ceros()
    {
        var report = await _reports.DayAsync(Hoy().AddDays(-10), CancellationToken.None);

        Assert.Equal(0, report.SalesCount);
        Assert.Equal(0, report.TotalMinor);
        Assert.Empty(report.ByMethod);
        Assert.Empty(report.TopProducts);
    }

    [Fact]
    public async Task El_reporte_del_turno_cuenta_sus_ventas()
    {
        await VenderAsync("AGU-600");
        await VenderAsync("CAF-250");

        var session = await _db.CashSessions.AsNoTracking().SingleAsync();
        var report = await _reports.ShiftAsync(session.Id, CancellationToken.None);

        Assert.Equal(2, report.SalesCount);
        Assert.Equal(1200 + 7850, report.SalesTotalMinor);
        Assert.Equal(CashSessionStatus.Open.ToString(), report.Status);
    }

    private async Task VenderAsync(string sku)
    {
        var variant = await _db.ProductVariants.AsNoTracking().SingleAsync(x => x.Sku == sku);
        await _carts.AddVariantAsync(Terminal, variant.Id, Quantity.Scale, CancellationToken.None);

        var cash = await _db.PaymentMethods.AsNoTracking().SingleAsync(x => x.Code == "cash_ves");
        var sale = await _carts.GetAsync(Terminal, CancellationToken.None);

        await _carts.CheckoutAsync(
            Terminal,
            Ana,
            [new PaymentRequest(cash.Id, sale!.Lines.Sum(x => x.TotalMinor), null)],
            CancellationToken.None);
    }

    private static DateOnly Hoy() => DateOnly.FromDateTime(DateTime.Now);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
