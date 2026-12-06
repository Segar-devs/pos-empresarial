using Pos.Domain.Common;

namespace Pos.Domain.Sales;

/// <summary>Movimiento de efectivo de un turno, resumido para el cierre en papel.</summary>
public sealed record ShiftCashLine(string Label, long AmountMinor);

/// <summary>
/// Cierre de turno listo para imprimir. Es el documento que firma el cajero al entregar la gaveta.
/// </summary>
public sealed record ShiftCloseDocument(
    string BusinessName,
    string? BusinessTaxId,
    string TerminalId,
    Guid SessionId,
    string OpenedByName,
    string? ClosedByName,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt,
    long OpeningFloatMinor,
    long CashSalesMinor,
    long CashReturnsMinor,
    long WithdrawalsMinor,
    long DepositsMinor,
    long ExpectedCashMinor,
    long? CountedMinor,
    long? DifferenceMinor,
    int SalesCount,
    long SalesTotalMinor,
    int ReturnsCount,
    long ReturnsTotalMinor,
    string? Notes,
    Currency Currency);
