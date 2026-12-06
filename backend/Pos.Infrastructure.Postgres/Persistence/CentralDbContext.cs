using Microsoft.EntityFrameworkCore;
using Pos.Infrastructure.Postgres.Persistence.Entities;

namespace Pos.Infrastructure.Postgres.Persistence;

/// <summary>
/// Contexto del servidor central sobre PostgreSQL.
/// </summary>
/// <remarks>
/// No comparte migraciones con <c>LocalDbContext</c> (SQLite): son dos contextos y dos
/// historiales independientes que modelan el mismo dominio en almacenes distintos.
/// </remarks>
public sealed class CentralDbContext : DbContext
{
    public CentralDbContext(DbContextOptions<CentralDbContext> options)
        : base(options)
    {
    }

    public DbSet<InboxMessage> Inbox => Set<InboxMessage>();

    public DbSet<TerminalRecord> Terminals => Set<TerminalRecord>();

    public DbSet<SyncExceptionRecord> SyncExceptions => Set<SyncExceptionRecord>();

    public DbSet<ChangeLogEntry> ChangeLog => Set<ChangeLogEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<InboxMessage>(entity =>
        {
            entity.ToTable("inbox_message");
            entity.HasKey(x => x.Id);

            // Doble clave de idempotencia.
            entity.HasIndex(x => new { x.TerminalId, x.Sequence }).IsUnique();
            entity.HasIndex(x => x.EventId).IsUnique();

            entity.Property(x => x.TerminalId).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Type).HasMaxLength(64).IsRequired();
            entity.Property(x => x.AggregateId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
        });

        modelBuilder.Entity<TerminalRecord>(entity =>
        {
            entity.ToTable("terminal");
            entity.HasKey(x => x.TerminalId);
            entity.Property(x => x.TerminalId).HasMaxLength(32);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => x.BranchId);
        });

        modelBuilder.Entity<SyncExceptionRecord>(entity =>
        {
            entity.ToTable("sync_exception");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TerminalId, x.Sequence });
            entity.HasIndex(x => x.Resolution);

            entity.Property(x => x.TerminalId).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Severity).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Detail).HasColumnType("jsonb");
            entity.Property(x => x.Resolution).HasMaxLength(16).IsRequired();
            entity.Property(x => x.ResolvedBy).HasMaxLength(120);
        });

        modelBuilder.Entity<ChangeLogEntry>(entity =>
        {
            entity.ToTable("change_log");
            entity.HasKey(x => x.Version);
            entity.Property(x => x.Version).ValueGeneratedOnAdd();

            // La consulta del pull siempre es "version > cursor", en orden.
            entity.HasIndex(x => x.Version).IsUnique();
            entity.HasIndex(x => new { x.EntityType, x.EntityId });

            entity.Property(x => x.EntityType).HasMaxLength(32).IsRequired();
            entity.Property(x => x.EntityId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Operation).HasMaxLength(16).IsRequired();
            entity.Property(x => x.Payload).HasColumnType("jsonb").IsRequired();
        });
    }
}
