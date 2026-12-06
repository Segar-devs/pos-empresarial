using Microsoft.EntityFrameworkCore;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Rates;

namespace Pos.Infrastructure.Sqlite.Settings;

public sealed record RateView(string Source, decimal Rate, DateTimeOffset EffectiveFrom, long Version);

public sealed record SettingsView(
    string Name,
    string? TaxId,
    string? Address,
    string? Phone,
    bool PricesIncludeTax,
    int RoundingMinor,
    string? TicketFooter,
    bool SetupCompleted,
    DisplayCurrency DisplayCurrency,
    DisplayCurrency CartCurrency,
    decimal TaxRatePercent,
    IReadOnlyList<RateView> Rates,
    RateSyncView? RateSync = null);

public sealed record SettingsInput(
    string Name,
    string? TaxId,
    string? Address,
    string? Phone,
    bool PricesIncludeTax,
    int RoundingMinor,
    string? TicketFooter,
    DisplayCurrency DisplayCurrency = DisplayCurrency.Both,
    DisplayCurrency CartCurrency = DisplayCurrency.Both,
    decimal TaxRatePercent = 16m);

public sealed class SettingsValidationException(string message) : Exception(message);

/// <summary>
/// Datos del negocio y tasas de cambio.
/// </summary>
/// <remarks>
/// Las tasas se guardan como serie versionada: actualizar no sobrescribe la anterior, así una
/// venta pasada conserva la tasa con la que se cobró.
/// </remarks>
public sealed class SettingsService(LocalDbContext db, TimeProvider clock)
{
    public async Task<BusinessSettings> GetEntityAsync(CancellationToken cancellationToken)
    {
        var settings = await db.BusinessSettings
            .FirstOrDefaultAsync(x => x.Id == BusinessSettings.SingletonId, cancellationToken)
            .ConfigureAwait(false);

        if (settings is not null)
        {
            return settings;
        }

        settings = new BusinessSettings();
        db.BusinessSettings.Add(settings);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return settings;
    }

    public async Task<Dictionary<RateSource, decimal>> GetRatesAsync(CancellationToken cancellationToken)
    {
        var quotes = await GetRateQuotesAsync(cancellationToken).ConfigureAwait(false);

        return quotes.ToDictionary(x => x.Key, x => x.Value.Rate);
    }

    /// <summary>Tasas vigentes con su versión, para congelarlas en la línea de venta.</summary>
    public async Task<Dictionary<RateSource, RateQuote>> GetRateQuotesAsync(CancellationToken cancellationToken)
    {
        var rows = await db.ExchangeRates
            .AsNoTracking()
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return rows
            .GroupBy(x => x.Source)
            .ToDictionary(
                group => group.Key,
                group =>
                {
                    var latest = group
                        .OrderByDescending(x => x.Version)
                        .ThenByDescending(x => x.EffectiveFrom)
                        .First();

                    return new RateQuote(latest.Rate, latest.Version);
                });
    }

    public async Task<SettingsView> GetAsync(CancellationToken cancellationToken)
    {
        var settings = await GetEntityAsync(cancellationToken).ConfigureAwait(false);

        var rates = await db.ExchangeRates
            .AsNoTracking()
            .OrderByDescending(x => x.Version)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var latest = rates
            .GroupBy(x => x.Source)
            .Select(group => group.First())
            .OrderBy(x => x.Source)
            .Select(x => new RateView(x.Source.ToString(), x.Rate, x.EffectiveFrom, x.Version))
            .ToList();

        var tax = await db.TaxRates
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.IsDefault, cancellationToken)
            .ConfigureAwait(false);

        return ToView(settings, latest, tax is null ? 0m : tax.Rate * 100m);
    }

    public async Task<SettingsView> UpdateAsync(SettingsInput input, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new SettingsValidationException("El nombre del negocio es obligatorio.");
        }

        if (input.RoundingMinor is not (1 or 10 or 100))
        {
            throw new SettingsValidationException("El redondeo debe ser 0,01, 0,10 o 1,00.");
        }

        if (input.TaxRatePercent is < 0m or > 100m)
        {
            throw new SettingsValidationException("El IVA debe estar entre 0 y 100.");
        }

        var settings = await GetEntityAsync(cancellationToken).ConfigureAwait(false);

        settings.Name = input.Name.Trim();
        settings.TaxId = Limpiar(input.TaxId);
        settings.Address = Limpiar(input.Address);
        settings.Phone = Limpiar(input.Phone);
        settings.PricesIncludeTax = input.PricesIncludeTax;
        settings.RoundingMinor = input.RoundingMinor;
        settings.TicketFooter = Limpiar(input.TicketFooter);
        settings.DisplayCurrency = input.DisplayCurrency;
        settings.CartCurrency = input.CartCurrency;

        await ApplyTaxRateAsync(input.TaxRatePercent, cancellationToken).ConfigureAwait(false);

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return await GetAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Un solo IVA para el negocio: se edita aquí y arrastra a todos los productos que lo usan.
    /// El alta de producto ya no pregunta impuesto.
    /// </summary>
    private async Task ApplyTaxRateAsync(decimal percent, CancellationToken cancellationToken)
    {
        var rate = decimal.Round(percent / 100m, 5, MidpointRounding.AwayFromZero);
        var tax = await db.TaxRates
            .FirstOrDefaultAsync(x => x.IsDefault, cancellationToken)
            .ConfigureAwait(false);

        if (tax is null)
        {
            db.TaxRates.Add(new Domain.Catalog.TaxRate
            {
                Id = Guid.CreateVersion7(),
                Name = $"IVA {percent:0.##} %",
                Rate = rate,
                IsDefault = true,
            });

            return;
        }

        tax.Rate = rate;
    }

    public async Task<SettingsView> SetRateAsync(
        RateSource source,
        decimal rate,
        CancellationToken cancellationToken)
    {
        if (source == RateSource.Manual)
        {
            throw new SettingsValidationException("Solo se configuran las tasas BCV USD y BCV EUR.");
        }

        if (rate <= 0m || rate > 1_000_000m)
        {
            throw new SettingsValidationException("La tasa debe ser un número positivo.");
        }

        var lastVersion = await db.ExchangeRates
            .Where(x => x.Source == source)
            .MaxAsync(x => (long?)x.Version, cancellationToken)
            .ConfigureAwait(false) ?? 0;

        db.ExchangeRates.Add(new ExchangeRate
        {
            Id = Guid.CreateVersion7(),
            Source = source,
            Rate = decimal.Round(rate, 6, MidpointRounding.AwayFromZero),
            EffectiveFrom = clock.GetUtcNow(),
            Version = lastVersion + 1,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return await GetAsync(cancellationToken).ConfigureAwait(false);
    }

    private static SettingsView ToView(
        BusinessSettings settings,
        IReadOnlyList<RateView> rates,
        decimal taxRatePercent) => new(
        settings.Name,
        settings.TaxId,
        settings.Address,
        settings.Phone,
        settings.PricesIncludeTax,
        settings.RoundingMinor,
        settings.TicketFooter,
        settings.SetupCompleted,
        settings.DisplayCurrency,
        settings.CartCurrency,
        taxRatePercent,
        rates);

    private static string? Limpiar(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
