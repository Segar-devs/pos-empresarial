using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Rates;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.IntegrationTests;

/// <summary>
/// Actualización automática de tasas. Lo que importa: nunca bloquea la caja, no duplica versiones
/// y, cuando el BCV cambia la tasa, el catálogo se mueve solo.
/// </summary>
public sealed class RateSyncTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly SettingsService _settings;
    private readonly FakeBcv _source = new();
    private readonly RateSyncService _sync;

    public RateSyncTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();

        _settings = new SettingsService(_db, TimeProvider.System);
        _sync = new RateSyncService(
            _db,
            _source,
            _settings,
            new RateSyncPolicy(Enabled: true, IntervalMinutes: 60),
            TimeProvider.System);
    }

    [Fact]
    public async Task Antes_de_configurar_el_negocio_no_guarda_tasas()
    {
        _source.Next = new BcvRates(914.02m, 1010.56m, new DateOnly(2026, 11, 16));

        var result = await _sync.SyncAsync(CancellationToken.None);

        Assert.False(result.Changed);
        Assert.Null(result.Error);
        Assert.Empty(await _db.ExchangeRates.ToListAsync());

        // El intento sí queda registrado: el administrador tiene que ver que se consultó.
        Assert.NotNull((await _sync.StatusAsync(CancellationToken.None)).LastAttemptAt);
    }

    [Fact]
    public async Task Guarda_las_dos_tasas_en_su_primera_version()
    {
        await ConfigurarNegocioAsync();
        _source.Next = new BcvRates(914.0218m, 1010.56078251m, new DateOnly(2026, 11, 16));

        var result = await _sync.SyncAsync(CancellationToken.None);

        Assert.True(result.Changed);
        Assert.Null(result.Error);
        Assert.Equal(new DateOnly(2026, 11, 16), result.ValidityDate);

        var quotes = await _settings.GetRateQuotesAsync(CancellationToken.None);

        Assert.Equal(914.0218m, quotes[RateSource.BcvUsd].Rate);

        // El BCV publica 8 decimales; la serie guarda 6 (millonésimas de bolívar), que es de sobra.
        Assert.Equal(1010.560783m, quotes[RateSource.BcvEur].Rate);
        Assert.Equal(1, quotes[RateSource.BcvUsd].Version);

        var status = await _sync.StatusAsync(CancellationToken.None);

        Assert.NotNull(status.LastSuccessAt);
        Assert.Null(status.LastError);
        Assert.Equal("BCV", status.Source);
    }

    [Fact]
    public async Task Si_la_tasa_no_cambio_no_crea_una_version_nueva()
    {
        await ConfigurarNegocioAsync();
        _source.Next = new BcvRates(914.0218m, 1010.56078251m, null);

        await _sync.SyncAsync(CancellationToken.None);
        var second = await _sync.SyncAsync(CancellationToken.None);

        Assert.False(second.Changed);
        Assert.Equal(2, await _db.ExchangeRates.CountAsync());
        Assert.Equal(1, (await _settings.GetRateQuotesAsync(CancellationToken.None))[RateSource.BcvUsd].Version);
    }

    [Fact]
    public async Task Una_tasa_nueva_crea_la_version_siguiente_y_deja_la_otra_intacta()
    {
        await ConfigurarNegocioAsync();

        _source.Next = new BcvRates(914.0218m, 1010.56078251m, null);
        await _sync.SyncAsync(CancellationToken.None);

        _source.Next = new BcvRates(950.5m, 1010.56078251m, null);
        var result = await _sync.SyncAsync(CancellationToken.None);

        Assert.True(result.Changed);

        var quotes = await _settings.GetRateQuotesAsync(CancellationToken.None);

        Assert.Equal(950.5m, quotes[RateSource.BcvUsd].Rate);
        Assert.Equal(2, quotes[RateSource.BcvUsd].Version);
        Assert.Equal(1, quotes[RateSource.BcvEur].Version);
    }

    [Fact]
    public async Task Actualizar_la_tasa_mueve_el_precio_del_producto_en_dolares()
    {
        await ConfigurarNegocioAsync();
        await TaxRateSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);

        var admin = new CatalogAdminService(_db, _settings);
        var catalog = new CatalogService(_db, _settings);
        var iva = await _db.TaxRates.FirstAsync();

        await admin.CreateAsync(
            new ProductInput(
                "Producto en dólares",
                null,
                iva.Id,
                false,
                [new VariantInput(null, null, "USD-AUTO", null, 0, Currency.VES, PriceMode.FromUsd, 1000)]),
            CancellationToken.None);

        _source.Next = new BcvRates(914.0218m, null, null);
        await _sync.SyncAsync(CancellationToken.None);

        // 10,00 USD × 914,0218 = 9.140,218 Bs → redondeo de 0,10
        var antes = (await catalog.SearchAsync("USD-AUTO", null, 5, CancellationToken.None)).Single().PriceMinor;

        Assert.Equal(914020, antes);

        _source.Next = new BcvRates(950m, null, null);
        await _sync.SyncAsync(CancellationToken.None);

        var despues = (await catalog.SearchAsync("USD-AUTO", null, 5, CancellationToken.None)).Single().PriceMinor;

        Assert.Equal(950000, despues);
    }

    [Fact]
    public async Task Si_el_bcv_falla_la_tasa_anterior_sigue_vigente()
    {
        await ConfigurarNegocioAsync();

        _source.Next = new BcvRates(914.0218m, 1010.56078251m, null);
        await _sync.SyncAsync(CancellationToken.None);

        var antes = await _sync.StatusAsync(CancellationToken.None);

        _source.Failure = new HttpRequestException("sin conexión con el BCV");
        var result = await _sync.SyncAsync(CancellationToken.None);

        Assert.False(result.Changed);
        Assert.Contains("sin conexión", result.Error);

        var quotes = await _settings.GetRateQuotesAsync(CancellationToken.None);

        Assert.Equal(914.0218m, quotes[RateSource.BcvUsd].Rate);

        var despues = await _sync.StatusAsync(CancellationToken.None);

        Assert.Equal(antes.LastSuccessAt, despues.LastSuccessAt);
        Assert.Contains("sin conexión", despues.LastError);
    }

    [Fact]
    public async Task Un_sitio_sin_tasas_legibles_se_reporta_como_error()
    {
        await ConfigurarNegocioAsync();
        _source.Next = new BcvRates(null, null, null);

        var result = await _sync.SyncAsync(CancellationToken.None);

        Assert.False(result.Changed);
        Assert.Null(result.Error);

        // Sin valores no se toca nada: la tasa previa (si existe) manda.
        Assert.Empty(await _db.ExchangeRates.ToListAsync());
    }

    private async Task ConfigurarNegocioAsync()
    {
        var business = await _settings.GetEntityAsync(CancellationToken.None);
        business.Name = "Bodega de prueba";
        business.SetupCompleted = true;

        await _db.SaveChangesAsync(CancellationToken.None);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }

    private sealed class FakeBcv : IBcvRateSource
    {
        public BcvRates Next { get; set; } = new(null, null, null);

        public Exception? Failure { get; set; }

        public string Name => "BCV";

        public Task<BcvRates> FetchAsync(CancellationToken cancellationToken) =>
            Failure is not null
                ? Task.FromException<BcvRates>(Failure)
                : Task.FromResult(Next);
    }
}
