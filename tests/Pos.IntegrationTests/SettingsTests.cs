using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Settings;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Settings;
using Pos.Infrastructure.Sqlite.Users;

namespace Pos.IntegrationTests;

/// <summary>
/// Ajustes del negocio, tasas BCV y usuarios. Lo importante: cambiar la tasa mueve el precio del
/// catálogo sin tocar producto por producto, y una venta pasada conserva la tasa con la que se cobró.
/// </summary>
public sealed class SettingsTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly SettingsService _settings;
    private readonly CatalogService _catalog;
    private readonly CatalogAdminService _admin;
    private readonly SetupService _setup;
    private readonly UsersService _users;
    private Guid _iva;
    private Guid _bebidas;

    public SettingsTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        CatalogSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        var clock = TimeProvider.System;

        _settings = new SettingsService(_db, clock);
        _catalog = new CatalogService(_db, _settings);
        _admin = new CatalogAdminService(_db, _settings);
        _setup = new SetupService(_db, _settings, clock);
        _users = new UsersService(_db);

        _iva = _db.TaxRates.Single(x => x.Name.StartsWith("IVA")).Id;
        _bebidas = _db.Categories.Single(x => x.Name == "Bebidas").Id;
    }

    // ------------------------------------------------------------------ tasas

    [Fact]
    public async Task Actualizar_la_tasa_recalcula_el_precio_del_catalogo()
    {
        await _settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);
        await CrearProductoEnDolaresAsync("DOL-1", referenciaUsd: 1000);

        var antes = await PrecioAsync("DOL-1");

        // 10,00 USD × 36,50 = 365,00 Bs
        Assert.Equal(36500, antes);

        await _settings.SetRateAsync(RateSource.BcvUsd, 40m, CancellationToken.None);

        var despues = await PrecioAsync("DOL-1");

        // 10,00 USD × 40,00 = 400,00 Bs, sin tocar el producto
        Assert.Equal(40000, despues);
    }

    [Fact]
    public async Task La_tasa_en_euros_se_aplica_a_los_productos_en_euros()
    {
        await _settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);
        await _settings.SetRateAsync(RateSource.BcvEur, 42m, CancellationToken.None);
        await CrearProductoEnEurosAsync("EUR-1", referenciaEur: 250);

        // 2,50 EUR × 42,00 = 105,00 Bs
        Assert.Equal(10500, await PrecioAsync("EUR-1"));
    }

    [Fact]
    public async Task Un_producto_fijo_en_bolivares_no_se_mueve_con_la_tasa()
    {
        await CrearProductoFijoAsync("FIJO-1", priceMinor: 1250);
        await _settings.SetRateAsync(RateSource.BcvUsd, 80m, CancellationToken.None);

        Assert.Equal(1250, await PrecioAsync("FIJO-1"));
    }

    [Fact]
    public async Task Cada_cambio_de_tasa_queda_versionado()
    {
        await _settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);
        await _settings.SetRateAsync(RateSource.BcvUsd, 37.2m, CancellationToken.None);
        await _settings.SetRateAsync(RateSource.BcvUsd, 38.1m, CancellationToken.None);

        var view = await _settings.GetAsync(CancellationToken.None);
        var usd = Assert.Single(view.Rates);

        Assert.Equal("BcvUsd", usd.Source);
        Assert.Equal(38.1m, usd.Rate);
        Assert.Equal(3, usd.Version);

        Assert.Equal(3, await _db.ExchangeRates.CountAsync(x => x.Source == RateSource.BcvUsd));
    }

    [Fact]
    public async Task Una_tasa_invalida_se_rechaza()
    {
        await Assert.ThrowsAsync<SettingsValidationException>(() =>
            _settings.SetRateAsync(RateSource.BcvUsd, 0m, CancellationToken.None));

        await Assert.ThrowsAsync<SettingsValidationException>(() =>
            _settings.SetRateAsync(RateSource.BcvUsd, -5m, CancellationToken.None));
    }

    [Fact]
    public async Task El_redondeo_configurado_se_aplica_al_precio_unitario()
    {
        var actual = await _settings.UpdateAsync(
            new SettingsInput("Bodega", null, null, null, true, 100, null),
            CancellationToken.None);

        Assert.Equal(100, actual.RoundingMinor);

        await _settings.SetRateAsync(RateSource.BcvUsd, 36.5432m, CancellationToken.None);
        await CrearProductoEnDolaresAsync("DOL-R", referenciaUsd: 1037);

        // 10,37 × 36,5432 = 378,95 Bs → redondeado a 379,00
        Assert.Equal(37900, await PrecioAsync("DOL-R"));
    }

    [Fact]
    public async Task La_moneda_de_visualizacion_se_guarda_y_se_devuelve()
    {
        var actual = await _settings.UpdateAsync(
            new SettingsInput(
                "Bodega",
                null,
                null,
                null,
                true,
                10,
                null,
                DisplayCurrency.Ves,
                DisplayCurrency.Both),
            CancellationToken.None);

        Assert.Equal(DisplayCurrency.Ves, actual.DisplayCurrency);
        Assert.Equal(DisplayCurrency.Both, actual.CartCurrency);

        var leido = await _settings.GetAsync(CancellationToken.None);

        Assert.Equal(DisplayCurrency.Ves, leido.DisplayCurrency);
        Assert.Equal(DisplayCurrency.Both, leido.CartCurrency);
    }

    [Fact]
    public async Task El_iva_se_configura_en_ajustes_y_lo_usan_los_productos_nuevos()
    {
        await _settings.UpdateAsync(
            new SettingsInput(
                "Bodega",
                null,
                null,
                null,
                true,
                10,
                null,
                DisplayCurrency.Both,
                DisplayCurrency.Both,
                8m),
            CancellationToken.None);

        var vista = await _settings.GetAsync(CancellationToken.None);

        Assert.Equal(8m, vista.TaxRatePercent);

        var iva = await _db.TaxRates.SingleAsync(x => x.IsDefault);

        Assert.Equal(0.08m, iva.Rate);

        // Un producto dado de alta sin impuesto toma el que está configurado.
        var id = await _admin.CreateAsync(
            new ProductInput(
                "Sin impuesto",
                null,
                null,
                false,
                [new VariantInput(null, null, "IVA-TEST", null, 1000, Currency.VES)]),
            CancellationToken.None);

        var product = await _db.Products.SingleAsync(x => x.Id == id);

        Assert.Equal(iva.Id, product.TaxRateId);
    }

    [Fact]
    public async Task Un_iva_fuera_de_rango_se_rechaza()
    {
        await Assert.ThrowsAsync<SettingsValidationException>(() =>
            _settings.UpdateAsync(
                new SettingsInput(
                    "Bodega",
                    null,
                    null,
                    null,
                    true,
                    10,
                    null,
                    DisplayCurrency.Both,
                    DisplayCurrency.Both,
                    101m),
                CancellationToken.None));
    }

    [Fact]
    public async Task Un_redondeo_no_soportado_se_rechaza()
    {
        await Assert.ThrowsAsync<SettingsValidationException>(() =>
            _settings.UpdateAsync(
                new SettingsInput("Bodega", null, null, null, true, 25, null),
                CancellationToken.None));
    }

    // ------------------------------------------------------------------ primer arranque

    [Fact]
    public async Task El_asistente_crea_negocio_administrador_y_tasas()
    {
        var estadoInicial = await _setup.StatusAsync(CancellationToken.None);

        Assert.False(estadoInicial.Completed);
        Assert.False(estadoInicial.HasUsers);

        await _setup.CompleteAsync(
            new SetupInput(
                "Bodega El Trigal",
                "J-40123456-7",
                "Dueño",
                "4321",
                36.5m,
                42m,
                true,
                Phone: "0414-1234567",
                Address: "Calle 5, local 2"),
            CancellationToken.None);

        var negocio = await _settings.GetEntityAsync(CancellationToken.None);

        Assert.Equal("Bodega El Trigal", negocio.Name);
        Assert.Equal("J-40123456-7", negocio.TaxId);
        Assert.Equal("0414-1234567", negocio.Phone);
        Assert.Equal("Calle 5, local 2", negocio.Address);
        Assert.True(negocio.SetupCompleted);

        var admin = await _db.Users.SingleAsync();

        Assert.Equal("Dueño", admin.Name);
        Assert.Equal(UserRole.Owner, admin.Role);
        Assert.True(PinHasher.Verify("4321", admin.PinHash, admin.PinSalt));

        var tasas = await _settings.GetRatesAsync(CancellationToken.None);

        Assert.Equal(36.5m, tasas[RateSource.BcvUsd]);
        Assert.Equal(42m, tasas[RateSource.BcvEur]);

        Assert.True((await _setup.StatusAsync(CancellationToken.None)).Completed);
    }

    [Fact]
    public async Task El_asistente_no_se_puede_ejecutar_dos_veces()
    {
        await _setup.CompleteAsync(
            new SetupInput("Bodega", null, "Dueño", "1111", null, null, true),
            CancellationToken.None);

        await Assert.ThrowsAsync<SetupAlreadyCompletedException>(() =>
            _setup.CompleteAsync(
                new SetupInput("Otra", null, "Otro", "2222", null, null, true),
                CancellationToken.None));
    }

    [Fact]
    public async Task Un_pin_corto_no_deja_instalar()
    {
        await Assert.ThrowsAsync<SettingsValidationException>(() =>
            _setup.CompleteAsync(
                new SetupInput("Bodega", null, "Dueño", "12", null, null, true),
                CancellationToken.None));

        Assert.Empty(await _db.Users.ToListAsync());
    }

    // ------------------------------------------------------------------ usuarios

    [Fact]
    public async Task El_administrador_crea_y_edita_usuarios()
    {
        var id = await _users.CreateAsync("Luis", UserRole.Cashier, "2222", CancellationToken.None);

        var luis = await _db.Users.SingleAsync(x => x.Id == id);

        Assert.Equal(UserRole.Cashier, luis.Role);
        Assert.True(PinHasher.Verify("2222", luis.PinHash, luis.PinSalt));

        await _users.UpdateAsync(id, "Luis Pérez", UserRole.Supervisor, "9876", CancellationToken.None);

        var editado = await _db.Users.SingleAsync(x => x.Id == id);

        Assert.Equal("Luis Pérez", editado.Name);
        Assert.Equal(UserRole.Supervisor, editado.Role);
        Assert.True(PinHasher.Verify("9876", editado.PinHash, editado.PinSalt));
        Assert.False(PinHasher.Verify("2222", editado.PinHash, editado.PinSalt));
    }

    [Fact]
    public async Task Sin_pin_nuevo_se_conserva_el_anterior()
    {
        var id = await _users.CreateAsync("Ana", UserRole.Cashier, "1234", CancellationToken.None);

        await _users.UpdateAsync(id, "Ana María", UserRole.Cashier, null, CancellationToken.None);

        var ana = await _db.Users.SingleAsync(x => x.Id == id);

        Assert.Equal("Ana María", ana.Name);
        Assert.True(PinHasher.Verify("1234", ana.PinHash, ana.PinSalt));
    }

    [Fact]
    public async Task No_se_puede_desactivar_a_si_mismo()
    {
        var id = await _users.CreateAsync("Dueño", UserRole.Owner, "1111", CancellationToken.None);

        await Assert.ThrowsAsync<UserValidationException>(() =>
            _users.DeactivateAsync(id, id, CancellationToken.None));
    }

    [Fact]
    public async Task No_se_puede_quedar_sin_administrador()
    {
        var unico = await _users.CreateAsync("Dueño", UserRole.Owner, "1111", CancellationToken.None);

        await Assert.ThrowsAsync<UserValidationException>(() =>
            _users.DeactivateAsync(unico, Guid.CreateVersion7(), CancellationToken.None));

        var otro = await _users.CreateAsync("Socia", UserRole.Owner, "2222", CancellationToken.None);

        await _users.DeactivateAsync(unico, otro, CancellationToken.None);

        Assert.False(await _db.Users.Where(x => x.Id == unico).Select(x => x.IsActive).SingleAsync());
    }

    [Fact]
    public async Task Un_nombre_repetido_y_activo_se_rechaza()
    {
        await _users.CreateAsync("Luis", UserRole.Cashier, "2222", CancellationToken.None);

        await Assert.ThrowsAsync<UserValidationException>(() =>
            _users.CreateAsync("Luis", UserRole.Cashier, "3333", CancellationToken.None));
    }

    // ------------------------------------------------------------------ ayudas

    private async Task<long> PrecioAsync(string sku)
    {
        var items = await _catalog.SearchAsync(sku, null, 10, CancellationToken.None);
        return items.Single(x => x.Sku == sku).PriceMinor;
    }

    private Task<Guid> CrearProductoFijoAsync(string sku, long priceMinor) =>
        _admin.CreateAsync(
            new ProductInput(
                $"Producto {sku}",
                _bebidas,
                _iva,
                false,
                [new VariantInput(null, null, sku, null, priceMinor, Currency.VES)]),
            CancellationToken.None);

    private Task<Guid> CrearProductoEnDolaresAsync(string sku, long referenciaUsd) =>
        _admin.CreateAsync(
            new ProductInput(
                $"Producto {sku}",
                _bebidas,
                _iva,
                false,
                [
                    new VariantInput(
                        null,
                        null,
                        sku,
                        null,
                        0,
                        Currency.VES,
                        PriceMode.FromUsd,
                        referenciaUsd),
                ]),
            CancellationToken.None);

    private Task<Guid> CrearProductoEnEurosAsync(string sku, long referenciaEur) =>
        _admin.CreateAsync(
            new ProductInput(
                $"Producto {sku}",
                _bebidas,
                _iva,
                false,
                [
                    new VariantInput(
                        null,
                        null,
                        sku,
                        null,
                        0,
                        Currency.VES,
                        PriceMode.FromEur,
                        referenciaEur),
                ]),
            CancellationToken.None);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
