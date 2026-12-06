using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Pos.Infrastructure.Sqlite.Persistence;

/// <summary>Fábrica para <c>dotnet ef</c> del almacén local del agente.</summary>
public sealed class LocalDbContextFactory : IDesignTimeDbContextFactory<LocalDbContext>
{
    public LocalDbContext CreateDbContext(string[] args)
    {
        var path = Environment.GetEnvironmentVariable("POS_AGENT_DB") ?? "pos-agent-design.db";

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseLocalSqlite(path)
            .Options;

        return new LocalDbContext(options);
    }
}
