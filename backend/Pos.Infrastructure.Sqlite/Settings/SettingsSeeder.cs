using Microsoft.EntityFrameworkCore;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Settings;

/// <summary>
/// Datos y tasas de demostración. En una instalación real el asistente de primer arranque los
/// pide, por eso esta siembra solo corre con los datos de demo activados.
/// </summary>
public static class SettingsSeeder
{
    public static async Task SeedIfEmptyAsync(LocalDbContext db, CancellationToken cancellationToken = default)
    {
        if (!await db.BusinessSettings.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            db.BusinessSettings.Add(new BusinessSettings
            {
                Name = "Bodega La Esquina",
                TaxId = "J-12345678-9",
                Address = "Av. Principal, local 4",
                Phone = "0414-0000000",
                PricesIncludeTax = true,
                RoundingMinor = 10,
                TicketFooter = "Gracias por su compra",
                SetupCompleted = true,
            });
        }

        if (!await db.ExchangeRates.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            var now = DateTimeOffset.UtcNow;

            db.ExchangeRates.AddRange(
                new ExchangeRate
                {
                    Id = Guid.CreateVersion7(),
                    Source = RateSource.BcvUsd,
                    Rate = 36.5432m,
                    EffectiveFrom = now,
                    Version = 1,
                },
                new ExchangeRate
                {
                    Id = Guid.CreateVersion7(),
                    Source = RateSource.BcvEur,
                    Rate = 39.8123m,
                    EffectiveFrom = now,
                    Version = 1,
                });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }
}
