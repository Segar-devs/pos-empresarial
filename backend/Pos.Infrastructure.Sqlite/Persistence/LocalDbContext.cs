using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Catalog;
using Pos.Domain.Payments;
using Pos.Domain.Sales;
using Pos.Domain.Users;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence.Converters;
using Pos.Infrastructure.Sqlite.Persistence.Entities;

namespace Pos.Infrastructure.Sqlite.Persistence;

/// <summary>
/// Contexto local del POS Agent sobre SQLite.
/// </summary>
public sealed class LocalDbContext : DbContext
{
    public LocalDbContext(DbContextOptions<LocalDbContext> options)
        : base(options)
    {
    }

    public DbSet<OutboxMessage> Outbox => Set<OutboxMessage>();

    public DbSet<SyncStateRecord> SyncState => Set<SyncStateRecord>();

    public DbSet<Sale> Sales => Set<Sale>();

    public DbSet<SaleLine> SaleLines => Set<SaleLine>();

    public DbSet<Cart> Carts => Set<Cart>();

    public DbSet<CartLine> CartLines => Set<CartLine>();

    public DbSet<Category> Categories => Set<Category>();

    public DbSet<TaxRate> TaxRates => Set<TaxRate>();

    public DbSet<Product> Products => Set<Product>();

    public DbSet<ProductVariant> ProductVariants => Set<ProductVariant>();

    public DbSet<PaymentMethod> PaymentMethods => Set<PaymentMethod>();

    public DbSet<SalePayment> SalePayments => Set<SalePayment>();

    public DbSet<User> Users => Set<User>();

    public DbSet<CashSession> CashSessions => Set<CashSession>();

    public DbSet<CashMovement> CashMovements => Set<CashMovement>();

    public DbSet<BusinessSettings> BusinessSettings => Set<BusinessSettings>();

    public DbSet<ExchangeRate> ExchangeRates => Set<ExchangeRate>();

    public DbSet<RateSyncRecord> RateSync => Set<RateSyncRecord>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<BusinessSettings>(entity =>
        {
            entity.ToTable("business_settings");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.TaxId).HasMaxLength(40);
            entity.Property(x => x.Address).HasMaxLength(240);
            entity.Property(x => x.Phone).HasMaxLength(40);
            entity.Property(x => x.TicketFooter).HasMaxLength(240);
            entity.Property(x => x.DisplayCurrency).HasConversion<string>().HasMaxLength(8).IsRequired();
            entity.Property(x => x.CartCurrency).HasConversion<string>().HasMaxLength(8).IsRequired();
        });

        modelBuilder.Entity<ExchangeRate>(entity =>
        {
            entity.ToTable("exchange_rate");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.Rate).HasConversion(new RateToMicrosConverter());
            entity.HasIndex(x => new { x.Source, x.EffectiveFrom });
        });

        modelBuilder.Entity<RateSyncRecord>(entity =>
        {
            entity.ToTable("rate_sync_state");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Source).HasMaxLength(16).IsRequired();
            entity.Property(x => x.LastError).HasMaxLength(300);
            entity.Property(x => x.LastAttemptAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.Property(x => x.LastSuccessAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
        });
        modelBuilder.Entity<CashSession>(entity =>
        {
            entity.ToTable("cash_session");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TerminalId, x.Status });

            entity.Property(x => x.TerminalId).HasMaxLength(32).IsRequired();
            entity.Property(x => x.OpenedByName).HasMaxLength(120).IsRequired();
            entity.Property(x => x.ClosedByName).HasMaxLength(120);
            entity.Property(x => x.Notes).HasMaxLength(500);
            entity.Property(x => x.Currency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.OpenedAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.Property(x => x.ClosedAt).HasConversion(new NullableDateTimeOffsetToUnixMsConverter());

            entity.Ignore(x => x.ExpectedCashMinor);
            entity.Ignore(x => x.CashSalesMinor);
            entity.Ignore(x => x.WithdrawalsMinor);
            entity.Ignore(x => x.DepositsMinor);

            entity.HasMany(x => x.Movements)
                .WithOne()
                .HasForeignKey(x => x.SessionId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CashMovement>(entity =>
        {
            entity.ToTable("cash_movement");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.SessionId);
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.Currency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(120);
            entity.Property(x => x.Reason).HasMaxLength(200);
            entity.Property(x => x.UserName).HasMaxLength(120);
            entity.Property(x => x.CreatedAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
        });
        modelBuilder.Entity<User>(entity =>
        {
            entity.ToTable("user");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.Role).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.PinHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.PinSalt).HasMaxLength(32).IsRequired();
            entity.HasIndex(x => x.Name);

            entity.Ignore(x => x.CanManage);
            entity.Ignore(x => x.IsOwner);
        });
        modelBuilder.Entity<PaymentMethod>(entity =>
        {
            entity.ToTable("payment_method");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(40).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Currency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.OfflinePolicy).HasConversion<string>().HasMaxLength(20).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });

        modelBuilder.Entity<SalePayment>(entity =>
        {
            entity.ToTable("sale_payment");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.MethodCode).HasMaxLength(40).IsRequired();
            entity.Property(x => x.MethodName).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Currency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.Reference).HasMaxLength(120);
            entity.HasIndex(x => x.SaleId);

            entity.HasOne<Sale>()
                .WithMany(x => x.Payments)
                .HasForeignKey(x => x.SaleId)
                .OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<Category>(entity =>
        {
            entity.ToTable("category");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(80).IsRequired();
            entity.HasIndex(x => x.SortOrder);
        });

        modelBuilder.Entity<TaxRate>(entity =>
        {
            entity.ToTable("tax_rate");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(60).IsRequired();
            entity.Property(x => x.Rate).HasConversion(new RateToBasisPointsConverter());
            entity.Ignore(x => x.IsExempt);
        });

        modelBuilder.Entity<Product>(entity =>
        {
            entity.ToTable("product");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.HasIndex(x => x.CategoryId);
            entity.HasIndex(x => x.Name);

            entity.HasMany(x => x.Variants)
                .WithOne()
                .HasForeignKey(x => x.ProductId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<ProductVariant>(entity =>
        {
            entity.ToTable("product_variant");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Sku).HasMaxLength(40);
            entity.Property(x => x.Barcode).HasMaxLength(64);
            entity.Property(x => x.Name).HasMaxLength(60);
            entity.Property(x => x.Currency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.PriceMode).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.SaleUnit).HasConversion<string>().HasMaxLength(12).IsRequired();

            entity.HasIndex(x => x.Sku).IsUnique();
            entity.HasIndex(x => x.Barcode);
            entity.HasIndex(x => x.ProductId);
        });

        modelBuilder.Entity<Cart>(entity =>
        {
            entity.ToTable("cart");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => new { x.TerminalId, x.Status });

            entity.Property(x => x.TerminalId).HasMaxLength(32).IsRequired();
            entity.Property(x => x.Currency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.CustomerName).HasMaxLength(80);
            entity.Property(x => x.CreatedAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.Property(x => x.UpdatedAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.Property(x => x.HeldAt).HasConversion(new DateTimeOffsetToUnixMsConverter());

            entity.HasMany(x => x.Lines)
                .WithOne()
                .HasForeignKey(x => x.CartId)
                .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<CartLine>(entity =>
        {
            entity.ToTable("cart_line");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Description).HasMaxLength(200).IsRequired();
            entity.Property(x => x.RateSource).HasMaxLength(16);
            entity.Property(x => x.SaleUnit).HasConversion<string>().HasMaxLength(12).IsRequired();
            entity.Property(x => x.CreatedAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.HasIndex(x => x.ProductVariantId);
        });
        modelBuilder.Entity<Sale>(entity =>
        {
            entity.ToTable("sale");
            entity.HasKey(x => x.Id);
            entity.HasIndex(x => x.CreatedAt);

            entity.Property(x => x.TerminalId).HasMaxLength(32).IsRequired();
            entity.Property(x => x.TotalCurrency).HasConversion<string>().HasMaxLength(3).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.Kind).HasConversion<string>().HasMaxLength(16).IsRequired();
            entity.Property(x => x.ReturnReason).HasMaxLength(200);
            entity.Property(x => x.CashierName).HasMaxLength(120);
            entity.Property(x => x.CreatedAt)
                .HasConversion(new DateTimeOffsetToUnixMsConverter());

            entity.HasMany(x => x.Lines)
                .WithOne()
                .HasForeignKey(x => x.SaleId)
                .OnDelete(DeleteBehavior.Cascade);

            // Importe compuesto: se persiste como dos columnas, no como objeto.
            entity.Ignore(x => x.Total);
        });
        modelBuilder.Entity<SaleLine>(entity =>
        {
            entity.ToTable("sale_line");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Description).HasMaxLength(200).IsRequired();
            entity.Property(x => x.RateSource).HasMaxLength(16);
            entity.Property(x => x.SaleUnit).HasConversion<string>().HasMaxLength(12).IsRequired();
            entity.Property(x => x.CreatedAt).HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.HasIndex(x => x.SaleId);
            entity.HasIndex(x => x.OriginalSaleLineId);
        });
        modelBuilder.Entity<OutboxMessage>(entity =>
        {
            entity.ToTable("outbox_event");
            entity.HasKey(x => x.EventId);
            entity.HasIndex(x => x.Sequence).IsUnique();
            entity.HasIndex(x => new { x.Status, x.NextAttemptAt });

            entity.Property(x => x.Type).HasMaxLength(64).IsRequired();
            entity.Property(x => x.AggregateId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Payload).IsRequired();
            entity.Property(x => x.Status).HasConversion<string>().HasMaxLength(16);
            entity.Property(x => x.LastError).HasMaxLength(2000);

            entity.Property(x => x.OccurredAtLocal)
                .HasConversion(new DateTimeOffsetToUnixMsConverter());
            entity.Property(x => x.NextAttemptAt)
                .HasConversion(new NullableDateTimeOffsetToUnixMsConverter());
        });

        modelBuilder.Entity<SyncStateRecord>(entity =>
        {
            entity.ToTable("sync_state");
            entity.HasKey(x => x.Id);
            entity.Property(x => x.LastSyncAt)
                .HasConversion(new NullableDateTimeOffsetToUnixMsConverter());
        });
    }
}
