using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Pos.Infrastructure.Postgres.Persistence;

/// <summary>
/// Fábrica usada por <c>dotnet ef</c> para generar migraciones sin arrancar la API.
/// </summary>
/// <remarks>
/// La cadena de conexión se toma de <c>POS_CENTRAL_DB</c>. Para generar una migración no se
/// necesita una base viva; para aplicarla, sí.
/// </remarks>
public sealed class CentralDbContextFactory : IDesignTimeDbContextFactory<CentralDbContext>
{
    public const string VariableEntorno = "POS_CENTRAL_DB";

    public CentralDbContext CreateDbContext(string[] args)
    {
        var connectionString =
            Environment.GetEnvironmentVariable(VariableEntorno)
            ?? "Host=127.0.0.1;Port=5432;Database=pos_dev;Username=pos_app;Password=CAMBIAR;";

        var options = new DbContextOptionsBuilder<CentralDbContext>()
            .UseNpgsql(connectionString, npgsql =>
                npgsql.MigrationsAssembly(typeof(CentralDbContext).Assembly.FullName))
            .Options;

        return new CentralDbContext(options);
    }
}
