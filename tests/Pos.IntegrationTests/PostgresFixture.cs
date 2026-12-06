using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Postgres.Persistence;

namespace Pos.IntegrationTests;

/// <summary>
/// Base de datos real para las pruebas de sincronización.
/// </summary>
/// <remarks>
/// Nunca usa la base de desarrollo: exige que el nombre contenga <c>test</c>, porque al inicio
/// de cada corrida se borra y se vuelve a migrar.
/// </remarks>
public sealed class PostgresFixture : IAsyncLifetime
{
    public string ConnectionString { get; }

    public PostgresFixture()
    {
        ConnectionString =
            Environment.GetEnvironmentVariable("POS_TEST_DB")
            ?? throw new InvalidOperationException(
                "Definir la variable POS_TEST_DB con una base de pruebas, por ejemplo: " +
                "Host=127.0.0.1;Port=5432;Database=pos_test;Username=pos_app;Password=***;");

        var databaseName = ConnectionString
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Select(x => x.Split('=', 2))
            .FirstOrDefault(x => x.Length == 2 && x[0].Trim().Equals("Database", StringComparison.OrdinalIgnoreCase))
            ?.ElementAtOrDefault(1);

        if (databaseName is null || !databaseName.Contains("test", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"POS_TEST_DB apunta a '{databaseName}', que no parece una base de pruebas. " +
                "Las pruebas borran la base al iniciar.");
        }
    }

    public CentralDbContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<CentralDbContext>()
            .UseNpgsql(ConnectionString)
            .Options;

        return new CentralDbContext(options);
    }

    public async Task InitializeAsync()
    {
        await using var db = CreateContext();

        // El rol de la aplicación no tiene CREATEDB ni debe tenerlo. Se recrea el esquema,
        // que además deja la base limpia entre corridas.
        await db.Database.ExecuteSqlRawAsync(
            "DROP SCHEMA IF EXISTS public CASCADE; CREATE SCHEMA public;");

        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;
}
