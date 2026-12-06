using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Catalog;

/// <summary>
/// Impuestos base de Venezuela. No son datos de demostración: sin al menos un impuesto no se
/// puede dar de alta un producto, así que se siembran en toda instalación.
/// </summary>
public static class TaxRateSeeder
{
    public static async Task SeedIfEmptyAsync(LocalDbContext db, CancellationToken cancellationToken = default)
    {
        await EnsureAsync(db, "IVA 16 %", 0.16m, isDefault: true, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(db, "IVA 8 %", 0.08m, isDefault: false, cancellationToken).ConfigureAwait(false);
        await EnsureAsync(db, "Exento", 0m, isDefault: false, cancellationToken).ConfigureAwait(false);

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Devuelve el impuesto con ese nombre y lo crea si no existe.</summary>
    public static async Task<TaxRate> EnsureAsync(
        LocalDbContext db,
        string name,
        decimal rate,
        bool isDefault,
        CancellationToken cancellationToken)
    {
        var existing = await db.TaxRates
            .FirstOrDefaultAsync(x => x.Name == name, cancellationToken)
            .ConfigureAwait(false);

        if (existing is not null)
        {
            return existing;
        }

        var tax = new TaxRate
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Rate = rate,
            IsDefault = isDefault,
        };

        db.TaxRates.Add(tax);

        return tax;
    }
}
