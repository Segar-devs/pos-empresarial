using Pos.Domain.Common;

namespace Pos.Domain.Cash;

public enum CashSessionStatus
{
    Open = 0,
    Closed = 1,
}

public enum CashMovementKind
{
    Opening = 0,
    Sale = 1,
    Withdrawal = 2,
    Deposit = 3,
    Closing = 4,

    /// <summary>Efectivo devuelto al cliente. Su importe es negativo: sale de la gaveta.</summary>
    Return = 5,
}

/// <summary>
/// Turno de caja de una terminal: el periodo entre abrir con un fondo y cerrar contando el
/// efectivo.
/// </summary>
/// <remarks>
/// Es la unidad de rendición de cuentas. Un turno pertenece a la <b>terminal</b>, no a la
/// sucursal: dos cajas no comparten gaveta. Solo puede haber uno abierto por terminal.
/// </remarks>
public sealed class CashSession
{
    public Guid Id { get; init; }

    public required string TerminalId { get; init; }

    public Guid OpenedByUserId { get; init; }

    public required string OpenedByName { get; init; }

    public DateTimeOffset OpenedAt { get; init; }

    /// <summary>Fondo inicial en unidades mínimas.</summary>
    public long OpeningFloatMinor { get; init; }

    public Currency Currency { get; init; } = Currency.VES;

    public CashSessionStatus Status { get; set; } = CashSessionStatus.Open;

    public DateTimeOffset? ClosedAt { get; set; }

    public Guid? ClosedByUserId { get; set; }

    public string? ClosedByName { get; set; }

    /// <summary>Efectivo contado al cerrar.</summary>
    public long? CountedMinor { get; set; }

    /// <summary>Contado menos esperado. Negativo es faltante.</summary>
    public long? DifferenceMinor { get; set; }

    public string? Notes { get; set; }

    public List<CashMovement> Movements { get; init; } = [];

    /// <summary>
    /// Efectivo que debería haber en la gaveta: fondo + ventas en efectivo − retiros + entradas.
    /// El vuelto ya viene descontado en el movimiento de venta.
    /// </summary>
    public long ExpectedCashMinor =>
        OpeningFloatMinor
        + Movements.Where(x => x.Kind == CashMovementKind.Sale).Sum(x => x.AmountMinor)
        + Movements.Where(x => x.Kind == CashMovementKind.Return).Sum(x => x.AmountMinor)
        - Movements.Where(x => x.Kind == CashMovementKind.Withdrawal).Sum(x => x.AmountMinor)
        + Movements.Where(x => x.Kind == CashMovementKind.Deposit).Sum(x => x.AmountMinor);

    public long CashSalesMinor =>
        Movements.Where(x => x.Kind == CashMovementKind.Sale).Sum(x => x.AmountMinor);

    /// <summary>Efectivo devuelto en el turno, en positivo para poder mostrarlo.</summary>
    public long CashReturnsMinor =>
        -Movements.Where(x => x.Kind == CashMovementKind.Return).Sum(x => x.AmountMinor);

    public long WithdrawalsMinor =>
        Movements.Where(x => x.Kind == CashMovementKind.Withdrawal).Sum(x => x.AmountMinor);

    public long DepositsMinor =>
        Movements.Where(x => x.Kind == CashMovementKind.Deposit).Sum(x => x.AmountMinor);
}

/// <summary>Movimiento de efectivo del turno.</summary>
public sealed class CashMovement
{
    public Guid Id { get; init; }

    public Guid SessionId { get; init; }

    public CashMovementKind Kind { get; init; }

    /// <summary>Importe neto en la gaveta. En una venta con vuelto, es lo que quedó.</summary>
    public long AmountMinor { get; init; }

    public Currency Currency { get; init; } = Currency.VES;

    public string? Reference { get; init; }

    public string? Reason { get; init; }

    public Guid? UserId { get; init; }

    public string? UserName { get; init; }

    public DateTimeOffset CreatedAt { get; init; }
}

public sealed class ShiftAlreadyOpenException()
    : Exception("Ya hay un turno abierto en esta caja.");

public sealed class NoOpenShiftException()
    : Exception("No hay un turno abierto. Abre la caja antes de cobrar.");

public sealed class ShiftNotOpenException()
    : Exception("El turno ya está cerrado.");

public sealed class CashAmountInvalidException()
    : Exception("El importe debe ser mayor que cero.");
