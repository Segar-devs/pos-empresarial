using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Cash;

/// <summary>
/// Apertura, movimientos y cierre del turno de caja.
/// </summary>
/// <remarks>
/// El efectivo esperado se deriva de los movimientos, nunca se escribe a mano: fondo + ventas en
/// efectivo − retiros + entradas. Así el arqueo es reproducible y auditable.
/// </remarks>
public sealed class CashService(LocalDbContext db, TimeProvider clock)
{
    public Task<CashSession?> GetOpenAsync(string terminalId, CancellationToken cancellationToken = default) =>
        db.CashSessions
            .Include(x => x.Movements)
            .Where(x => x.TerminalId == terminalId && x.Status == CashSessionStatus.Open)
            .OrderByDescending(x => x.OpenedAt)
            .FirstOrDefaultAsync(cancellationToken);

    /// <summary>Turno abierto, o el último cerrado para poder ver el resumen anterior.</summary>
    public Task<CashSession?> GetLatestAsync(string terminalId, CancellationToken cancellationToken = default) =>
        db.CashSessions
            .Include(x => x.Movements)
            .Where(x => x.TerminalId == terminalId)
            .OrderByDescending(x => x.OpenedAt)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<CashSession> OpenAsync(
        string terminalId,
        CashierRef cashier,
        long openingFloatMinor,
        CancellationToken cancellationToken = default)
    {
        if (openingFloatMinor < 0)
        {
            throw new CashAmountInvalidException();
        }

        var existing = await GetOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

        if (existing is not null)
        {
            throw new ShiftAlreadyOpenException();
        }

        var now = clock.GetUtcNow();

        var session = new CashSession
        {
            Id = Guid.CreateVersion7(),
            TerminalId = terminalId,
            OpenedByUserId = cashier.Id ?? Guid.Empty,
            OpenedByName = cashier.Name ?? "Cajero",
            OpenedAt = now,
            OpeningFloatMinor = openingFloatMinor,
            Currency = Currency.VES,
            Status = CashSessionStatus.Open,
        };

        db.CashSessions.Add(session);

        db.CashMovements.Add(new CashMovement
        {
            Id = Guid.CreateVersion7(),
            SessionId = session.Id,
            Kind = CashMovementKind.Opening,
            AmountMinor = openingFloatMinor,
            Currency = session.Currency,
            UserId = cashier.Id,
            UserName = cashier.Name,
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return session;
    }

    /// <summary>Retiro o entrada de efectivo durante el turno.</summary>
    public async Task<CashSession> RegisterMovementAsync(
        string terminalId,
        CashierRef cashier,
        CashMovementKind kind,
        long amountMinor,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        if (kind is not (CashMovementKind.Withdrawal or CashMovementKind.Deposit))
        {
            throw new ArgumentOutOfRangeException(nameof(kind), "Solo se registran retiros o entradas.");
        }

        if (amountMinor <= 0)
        {
            throw new CashAmountInvalidException();
        }

        var session = await GetOpenAsync(terminalId, cancellationToken).ConfigureAwait(false)
                      ?? throw new NoOpenShiftException();

        var now = clock.GetUtcNow();

        db.CashMovements.Add(new CashMovement
        {
            Id = Guid.CreateVersion7(),
            SessionId = session.Id,
            Kind = kind,
            AmountMinor = amountMinor,
            Currency = session.Currency,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            UserId = cashier.Id,
            UserName = cashier.Name,
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return (await GetOpenAsync(terminalId, cancellationToken).ConfigureAwait(false))!;
    }

    /// <summary>
    /// Cierra el turno comparando el efectivo contado con el esperado.
    /// </summary>
    public async Task<CashSession> CloseAsync(
        string terminalId,
        CashierRef cashier,
        long countedMinor,
        string? notes,
        CancellationToken cancellationToken = default)
    {
        if (countedMinor < 0)
        {
            throw new CashAmountInvalidException();
        }

        var session = await GetOpenAsync(terminalId, cancellationToken).ConfigureAwait(false)
                      ?? throw new ShiftNotOpenException();

        var now = clock.GetUtcNow();
        var expected = session.ExpectedCashMinor;

        session.Status = CashSessionStatus.Closed;
        session.ClosedAt = now;
        session.ClosedByUserId = cashier.Id;
        session.ClosedByName = cashier.Name;
        session.CountedMinor = countedMinor;
        session.DifferenceMinor = countedMinor - expected;
        session.Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim();

        db.CashMovements.Add(new CashMovement
        {
            Id = Guid.CreateVersion7(),
            SessionId = session.Id,
            Kind = CashMovementKind.Closing,
            AmountMinor = countedMinor,
            Currency = session.Currency,
            Reference = (countedMinor - expected).ToString(),
            UserId = cashier.Id,
            UserName = cashier.Name,
            CreatedAt = now,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return session;
    }
}
