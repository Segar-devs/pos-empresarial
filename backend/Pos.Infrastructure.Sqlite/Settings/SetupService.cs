using Microsoft.EntityFrameworkCore;
using Pos.Domain.Settings;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Settings;

public sealed record SetupStatus(bool Completed, bool HasUsers);

public sealed record SetupInput(
    string BusinessName,
    string? TaxId,
    string AdminName,
    string AdminPin,
    decimal? BcvUsd,
    decimal? BcvEur,
    bool PricesIncludeTax,
    string? Phone = null,
    string? Address = null);

public sealed class SetupAlreadyCompletedException()
    : Exception("La configuración inicial ya se completó.");

/// <summary>
/// Primer arranque: datos del negocio, tasas y el administrador que va a operar el sistema.
/// </summary>
/// <remarks>
/// Se ejecuta antes de cualquier login, así que no exige sesión. En cuanto hay un usuario o la
/// configuración está marcada como completa, deja de aceptar cambios.
/// </remarks>
public sealed class SetupService(LocalDbContext db, SettingsService settings, TimeProvider clock)
{
    public async Task<SetupStatus> StatusAsync(CancellationToken cancellationToken)
    {
        var config = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);
        var hasUsers = await db.Users.AnyAsync(cancellationToken).ConfigureAwait(false);

        return new SetupStatus(config.SetupCompleted || hasUsers, hasUsers);
    }

    public async Task<Guid> CompleteAsync(SetupInput input, CancellationToken cancellationToken)
    {
        var status = await StatusAsync(cancellationToken).ConfigureAwait(false);

        if (status.Completed)
        {
            throw new SetupAlreadyCompletedException();
        }

        if (string.IsNullOrWhiteSpace(input.BusinessName))
        {
            throw new SettingsValidationException("El nombre del negocio es obligatorio.");
        }

        if (string.IsNullOrWhiteSpace(input.AdminName))
        {
            throw new SettingsValidationException("El nombre del administrador es obligatorio.");
        }

        if (!PinHasher.IsValidPin(input.AdminPin))
        {
            throw new SettingsValidationException("El PIN debe tener entre 4 y 8 dígitos.");
        }

        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);

        var config = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        config.Name = input.BusinessName.Trim();
        config.TaxId = string.IsNullOrWhiteSpace(input.TaxId) ? null : input.TaxId.Trim();
        config.Phone = string.IsNullOrWhiteSpace(input.Phone) ? null : input.Phone.Trim();
        config.Address = string.IsNullOrWhiteSpace(input.Address) ? null : input.Address.Trim();
        config.PricesIncludeTax = input.PricesIncludeTax;
        config.SetupCompleted = true;

        var (hash, salt) = PinHasher.Hash(input.AdminPin);

        var admin = new User
        {
            Id = Guid.CreateVersion7(),
            Name = input.AdminName.Trim(),
            Role = UserRole.Owner,
            PinHash = hash,
            PinSalt = salt,
        };

        db.Users.Add(admin);

        var now = clock.GetUtcNow();

        if (input.BcvUsd is { } usd && usd > 0m)
        {
            db.ExchangeRates.Add(NuevaTasa(RateSource.BcvUsd, usd, now));
        }

        if (input.BcvEur is { } eur && eur > 0m)
        {
            db.ExchangeRates.Add(NuevaTasa(RateSource.BcvEur, eur, now));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return admin.Id;
    }

    private static ExchangeRate NuevaTasa(RateSource source, decimal rate, DateTimeOffset now) => new()
    {
        Id = Guid.CreateVersion7(),
        Source = source,
        Rate = decimal.Round(rate, 6, MidpointRounding.AwayFromZero),
        EffectiveFrom = now,
        Version = 1,
    };
}
