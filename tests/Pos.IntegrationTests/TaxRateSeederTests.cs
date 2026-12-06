using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.IntegrationTests;

/// <summary>
/// Un equipo recién instalado tiene que poder crear un producto sin cargar nada a mano: los
/// impuestos base van en la instalación, no en los datos de demostración.
/// </summary>
public sealed class TaxRateSeederTests : IDisposable
{
    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;

    public TaxRateSeederTests()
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
    public async Task Un_equipo_nuevo_tiene_los_impuestos_base()
    {
        await TaxRateSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);

        var taxes = await _db.TaxRates.OrderBy(x => x.Name).ToListAsync();

        Assert.Contains(taxes, x => x.Name == "IVA 16 %" && x.Rate == 0.16m && x.IsDefault);
        Assert.Contains(taxes, x => x.Name == "IVA 8 %");
        Assert.Contains(taxes, x => x.Name == "Exento" && x.Rate == 0m);
    }

    [Fact]
    public async Task Sembrar_dos_veces_no_duplica_impuestos()
    {
        await TaxRateSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);
        await TaxRateSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);

        Assert.Equal(3, await _db.TaxRates.CountAsync());
    }

    [Fact]
    public async Task El_catalogo_de_demostracion_reutiliza_los_impuestos_existentes()
    {
        await TaxRateSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);
        await CatalogSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);

        // El seed de demo usa IVA 16 % y Exento; no crea una copia de ellos.
        Assert.Equal(1, await _db.TaxRates.CountAsync(x => x.Name == "IVA 16 %"));
        Assert.Equal(1, await _db.TaxRates.CountAsync(x => x.Name == "Exento"));
        Assert.True(await _db.Products.AnyAsync());
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
