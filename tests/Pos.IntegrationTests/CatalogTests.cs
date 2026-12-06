using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.IntegrationTests;

public sealed class CatalogTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;
    private readonly CatalogService _catalog;

    public CatalogTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        CatalogSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        _catalog = new CatalogService(_db, new SettingsService(_db, TimeProvider.System));
    }

    [Fact]
    public async Task Busca_ignorando_tildes()
    {
        var results = await _catalog.SearchAsync("cafe", null, 20, CancellationToken.None);

        Assert.Contains(results, x => x.Name.Contains("Café", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Busca_por_codigo_de_barras_y_lo_pone_primero()
    {
        var results = await _catalog.SearchAsync("7591234500033", null, 20, CancellationToken.None);

        Assert.NotEmpty(results);
        Assert.Equal("CAF-250", results[0].Sku);
    }

    [Fact]
    public async Task Busca_por_sku()
    {
        var results = await _catalog.SearchAsync("CAM-M", null, 20, CancellationToken.None);

        var item = Assert.Single(results);
        Assert.Equal("Camiseta básica", item.Name);
        Assert.Equal("Talla M", item.VariantName);
    }

    [Fact]
    public async Task Filtra_por_categoria()
    {
        var categories = await _catalog.GetCategoriesAsync(CancellationToken.None);
        var bebidas = categories.Single(x => x.Name == "Bebidas");

        var results = await _catalog.SearchAsync(null, bebidas.Id, 50, CancellationToken.None);

        Assert.Equal(4, results.Count);
        Assert.All(results, x => Assert.Equal("Bebidas", x.CategoryName));
    }

    [Fact]
    public async Task Sin_resultados_devuelve_lista_vacia()
    {
        var results = await _catalog.SearchAsync("zzzz-no-existe", null, 20, CancellationToken.None);

        Assert.Empty(results);
    }

    [Fact]
    public async Task Trae_la_tasa_de_impuesto_de_cada_producto()
    {
        var results = await _catalog.SearchAsync("PAN-CAM", null, 5, CancellationToken.None);

        var pan = Assert.Single(results);
        Assert.Equal(0, pan.TaxRateBp);
        Assert.Equal("Exento", pan.TaxName);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
