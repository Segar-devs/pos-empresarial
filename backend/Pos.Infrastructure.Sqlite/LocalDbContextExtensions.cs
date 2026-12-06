using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite;

public static class LocalDbContextExtensions
{
    /// <summary>
    /// Configuración recomendada para el POS Agent: ruta del archivo, PRAGMA de WAL e
    /// integridad aplicados al abrir la conexión.
    /// </summary>
    public static DbContextOptionsBuilder<TContext> UseLocalSqlite<TContext>(
        this DbContextOptionsBuilder<TContext> builder,
        string databasePath)
        where TContext : DbContext
    {
        builder.UseSqlite($"Data Source={databasePath}");
        builder.AddInterceptors(new SqlitePragmaInterceptor());
        return builder;
    }

    /// <inheritdoc cref="UseLocalSqlite{TContext}(DbContextOptionsBuilder{TContext}, string)"/>
    public static DbContextOptionsBuilder UseLocalSqlite(
        this DbContextOptionsBuilder builder,
        string databasePath)
    {
        builder.UseSqlite($"Data Source={databasePath}");
        builder.AddInterceptors(new SqlitePragmaInterceptor());
        return builder;
    }
}
