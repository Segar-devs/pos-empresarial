using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.IntegrationTests;

public sealed class CatalogAdminTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly CatalogAdminService _admin;
    private Guid _iva;
    private Guid _bebidas;

    public CatalogAdminTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        CatalogSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        _admin = new CatalogAdminService(_db, new SettingsService(_db, TimeProvider.System));
        _iva = _db.TaxRates.Single(x => x.Name.StartsWith("IVA")).Id;
        _bebidas = _db.Categories.Single(x => x.Name == "Bebidas").Id;
    }

    [Fact]
    public async Task Crear_un_producto_con_su_variante()
    {
        var id = await _admin.CreateAsync(Entrada("Té verde", "TE-1", 4500), CancellationToken.None);

        var product = await _db.Products.Include(x => x.Variants).SingleAsync(x => x.Id == id);

        Assert.Equal("Té verde", product.Name);
        Assert.Equal(_bebidas, product.CategoryId);
        Assert.Single(product.Variants);
        Assert.Equal("TE-1", product.Variants[0].Sku);
        Assert.Equal(4500, product.Variants[0].PriceMinor);
    }

    [Fact]
    public async Task Un_producto_sin_sku_se_guarda_igual()
    {
        var entrada = new ProductInput(
            "Pan suelto",
            _bebidas,
            _iva,
            true,
            [new VariantInput(null, null, null, null, 3000, Currency.VES)]);

        var id = await _admin.CreateAsync(entrada, CancellationToken.None);

        var product = await _db.Products.Include(x => x.Variants).SingleAsync(x => x.Id == id);

        Assert.Null(product.Variants[0].Sku);
    }

    [Fact]
    public async Task Varios_productos_pueden_quedarse_sin_sku()
    {
        for (var i = 0; i < 2; i++)
        {
            await _admin.CreateAsync(
                new ProductInput(
                    $"Suelto {i}",
                    _bebidas,
                    _iva,
                    true,
                    [new VariantInput(null, null, null, null, 1000 + i, Currency.VES)]),
                CancellationToken.None);
        }

        Assert.Equal(2, await _db.ProductVariants.CountAsync(x => x.Sku == null));
    }

    [Fact]
    public async Task Un_sku_repetido_se_rechaza()
    {
        await Assert.ThrowsAsync<CatalogValidationException>(() =>
            _admin.CreateAsync(Entrada("Otro café", "CAF-250", 9000), CancellationToken.None));
    }

    [Fact]
    public async Task Un_codigo_de_barras_repetido_se_rechaza()
    {
        await Assert.ThrowsAsync<CatalogValidationException>(() =>
            _admin.CreateAsync(
                new ProductInput("Otro", _bebidas, _iva, true,
                    [new VariantInput(null, null, "NUEVO-1", "7591234500019", 100, Currency.VES)]),
                CancellationToken.None));
    }

    [Fact]
    public async Task Actualizar_cambia_el_precio_y_desactiva_las_variantes_quitadas()
    {
        var id = await _admin.CreateAsync(
            new ProductInput("Camisa", _bebidas, _iva, true,
            [
                new VariantInput(null, "S", "CAMX-S", null, 8900, Currency.VES),
                new VariantInput(null, "M", "CAMX-M", null, 8900, Currency.VES),
            ]),
            CancellationToken.None);

        var product = await _db.Products.Include(x => x.Variants).SingleAsync(x => x.Id == id);
        var tallaS = product.Variants.Single(x => x.Sku == "CAMX-S");

        await _admin.UpdateAsync(
            id,
            new ProductInput("Camisa nueva", _bebidas, _iva, true,
            [
                new VariantInput(tallaS.Id, "S", "CAMX-S", null, 9900, Currency.VES),
            ]),
            CancellationToken.None);

        var actualizado = await _db.Products.Include(x => x.Variants).AsNoTracking().SingleAsync(x => x.Id == id);

        Assert.Equal("Camisa nueva", actualizado.Name);
        Assert.Equal(9900, actualizado.Variants.Single(x => x.Sku == "CAMX-S").PriceMinor);
        Assert.False(actualizado.Variants.Single(x => x.Sku == "CAMX-M").IsActive);
    }

    [Fact]
    public async Task La_baja_es_logica()
    {
        var id = await _admin.CreateAsync(Entrada("Temporal", "TMP-1", 100), CancellationToken.None);

        await _admin.DeactivateAsync(id, CancellationToken.None);

        var product = await _db.Products.Include(x => x.Variants).SingleAsync(x => x.Id == id);

        Assert.False(product.IsActive);
        Assert.All(product.Variants, x => Assert.False(x.IsActive));
    }

    [Fact]
    public async Task Importar_csv_crea_y_actualiza()
    {
        const string csv = "sku,barcode,nombre,variante,categoria,impuesto,precio,moneda\n" +
                           "IMP-1,7590000000001,Producto importado,,Bebidas,IVA 16 %,\"1250,50\",VES\n" +
                           "CAF-250,,Café molido 250 g,,Bebidas,IVA 16 %,80.00,VES\n";

        var result = await _admin.ImportAsync(csv, CancellationToken.None);

        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Updated);
        Assert.Equal(0, result.Skipped);
        Assert.Empty(result.Errors);

        var importado = await _db.ProductVariants.SingleAsync(x => x.Sku == "IMP-1");
        Assert.Equal(125050, importado.PriceMinor);

        var actualizado = await _db.ProductVariants.SingleAsync(x => x.Sku == "CAF-250");
        Assert.Equal(8000, actualizado.PriceMinor);
    }

    [Fact]
    public async Task Importar_crea_categorias_que_no_existen()
    {
        const string csv = "sku,barcode,nombre,variante,categoria,impuesto,precio\n" +
                           "FER-1,,Destornillador,,Ferretería,IVA 16 %,5000\n";

        await _admin.ImportAsync(csv, CancellationToken.None);

        Assert.True(await _db.Categories.AnyAsync(x => x.Name == "Ferretería"));
    }

    [Fact]
    public async Task Un_csv_sin_columnas_obligatorias_se_rechaza()
    {
        await Assert.ThrowsAsync<CatalogValidationException>(() =>
            _admin.ImportAsync("sku,nombre\nA,B\n", CancellationToken.None));
    }

    [Fact]
    public async Task Una_fila_con_impuesto_desconocido_se_reporta_y_no_frena_el_resto()
    {
        const string csv = "sku,barcode,nombre,variante,categoria,impuesto,precio\n" +
                           "OK-1,,Bien,,Bebidas,IVA 16 %,1000\n" +
                           "MAL-1,,Mal,,Bebidas,IVA 99 %,1000\n";

        var result = await _admin.ImportAsync(csv, CancellationToken.None);

        Assert.Equal(1, result.Created);
        Assert.Equal(1, result.Skipped);
        Assert.Single(result.Errors);
        Assert.Contains("Impuesto desconocido", result.Errors[0]);
    }

    [Fact]
    public async Task Un_producto_sin_impuesto_usa_el_predeterminado()
    {
        var id = await _admin.CreateAsync(
            new ProductInput(
                "Sin impuesto",
                _bebidas,
                null,
                false,
                [new VariantInput(null, null, "SIN-IVA", null, 100, Currency.VES)]),
            CancellationToken.None);

        var product = await _db.Products.SingleAsync(x => x.Id == id);
        var iva = await _db.TaxRates.SingleAsync(x => x.IsDefault);

        Assert.Equal(iva.Id, product.TaxRateId);
    }

    private ProductInput Entrada(string name, string sku, long price) =>
        new(name, _bebidas, _iva, true, [new VariantInput(null, null, sku, null, price, Currency.VES)]);

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
