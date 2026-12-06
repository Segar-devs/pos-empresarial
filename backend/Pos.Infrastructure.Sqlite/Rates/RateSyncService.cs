using Microsoft.EntityFrameworkCore;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.Infrastructure.Sqlite.Rates;

/// <summary>Cómo está configurada la actualización automática.</summary>
public sealed record RateSyncPolicy(bool Enabled, int IntervalMinutes);

/// <summary>Estado visible para el administrador.</summary>
public sealed record RateSyncView(
    bool Enabled,
    int IntervalMinutes,
    DateTimeOffset? LastAttemptAt,
    DateTimeOffset? LastSuccessAt,
    string? LastError,
    string Source);

public sealed record RateSyncResult(
    bool Changed,
    decimal? Usd,
    decimal? Eur,
    DateOnly? ValidityDate,
    string? Error);

/// <summary>
/// Trae las tasas del BCV y las guarda como una nueva versión de la serie.
/// </summary>
/// <remarks>
/// <para>
/// Si la tasa publicada es la misma que ya está vigente, no se crea una versión: el historial dice
/// cuándo cambió el valor, no cuándo se consultó.
/// </para>
/// <para>
/// Un fallo de red o una página distinta no rompen nada: se registra el error, la tasa anterior
/// sigue vigente y las ventas continúan. La automatización nunca puede bloquear la caja.
/// </para>
/// </remarks>
public sealed class RateSyncService(
    LocalDbContext db,
    IBcvRateSource source,
    SettingsService settings,
    RateSyncPolicy policy,
    TimeProvider clock)
{
    public async Task<RateSyncView> StatusAsync(CancellationToken cancellationToken)
    {
        var row = await db.RateSync
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == RateSyncRecord.SingletonId, cancellationToken)
            .ConfigureAwait(false);

        return new RateSyncView(
            policy.Enabled,
            policy.IntervalMinutes,
            row?.LastAttemptAt,
            row?.LastSuccessAt,
            row?.LastError,
            row?.Source ?? source.Name);
    }

    public async Task<RateSyncResult> SyncAsync(CancellationToken cancellationToken)
    {
        var row = await GetOrCreateAsync(cancellationToken).ConfigureAwait(false);
        row.LastAttemptAt = clock.GetUtcNow();
        row.Source = source.Name;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        // Antes de la configuración inicial no hay negocio: no se inventan tasas para "Mi Negocio".
        var business = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        if (!business.SetupCompleted)
        {
            return new RateSyncResult(false, null, null, null, null);
        }

        try
        {
            var rates = await source.FetchAsync(cancellationToken).ConfigureAwait(false);
            var current = await settings.GetRateQuotesAsync(cancellationToken).ConfigureAwait(false);

            var changed = await ApplyAsync(RateSource.BcvUsd, rates.Usd, current, cancellationToken)
                .ConfigureAwait(false);

            changed |= await ApplyAsync(RateSource.BcvEur, rates.Eur, current, cancellationToken)
                .ConfigureAwait(false);

            row.LastSuccessAt = clock.GetUtcNow();
            row.LastError = null;
            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

            return new RateSyncResult(changed, rates.Usd, rates.Eur, rates.ValidityDate, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            await RecordErrorAsync(row, ex).ConfigureAwait(false);

            return new RateSyncResult(false, null, null, null, row.LastError);
        }
    }

    private async Task<bool> ApplyAsync(
        RateSource target,
        decimal? fetched,
        IReadOnlyDictionary<RateSource, RateQuote> current,
        CancellationToken cancellationToken)
    {
        if (fetched is not { } rate || rate <= 0m)
        {
            return false;
        }

        var value = decimal.Round(rate, 6, MidpointRounding.AwayFromZero);

        if (current.TryGetValue(target, out var quote)
            && decimal.Round(quote.Rate, 6, MidpointRounding.AwayFromZero) == value)
        {
            return false;
        }

        await settings.SetRateAsync(target, value, cancellationToken).ConfigureAwait(false);

        return true;
    }

    private async Task RecordErrorAsync(RateSyncRecord row, Exception exception)
    {
        var message = exception.Message.ReplaceLineEndings(" ").Trim();
        row.LastError = message.Length <= 300 ? message : message[..300];

        try
        {
            await db.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (DbUpdateException)
        {
            // Si tampoco se puede escribir el error, la caja sigue vendiendo con la tasa anterior.
        }
    }

    private async Task<RateSyncRecord> GetOrCreateAsync(CancellationToken cancellationToken)
    {
        var row = await db.RateSync
            .FirstOrDefaultAsync(x => x.Id == RateSyncRecord.SingletonId, cancellationToken)
            .ConfigureAwait(false);

        if (row is not null)
        {
            return row;
        }

        row = new RateSyncRecord { Id = RateSyncRecord.SingletonId, Source = source.Name };
        db.RateSync.Add(row);

        return row;
    }
}
