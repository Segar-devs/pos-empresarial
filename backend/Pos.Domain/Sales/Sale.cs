using Pos.Domain.Catalog;
using Pos.Domain.Common;

namespace Pos.Domain.Sales;

/// <summary>Qué es el documento: una venta o la devolución de una venta.</summary>
public enum SaleKind
{
    Sale = 0,

    /// <summary>Devolución total o parcial. Sus importes son lo que sale de la caja.</summary>
    Return = 1,
}

public enum SaleStatus
{
    Completed = 0,
    Voided = 1,
}

/// <summary>
/// Venta registrada en la terminal.
/// </summary>
/// <remarks>
/// Las líneas se copian del carrito al cobrar: el histórico no depende de que el carrito siga
/// existiendo ni de que el catálogo no cambie.
/// </remarks>
public sealed class Sale
{
    public Guid Id { get; init; }

    public required string TerminalId { get; init; }

    /// <summary>Importe en unidades mínimas. Se guarda en columna propia junto con la moneda.</summary>
    public long TotalMinor { get; init; }

    public Currency TotalCurrency { get; init; }

    public DateTimeOffset CreatedAt { get; init; }

    public SaleStatus Status { get; init; } = SaleStatus.Completed;

    /// <summary>Si es una venta o una devolución.</summary>
    public SaleKind Kind { get; init; } = SaleKind.Sale;

    /// <summary>Venta devuelta. Solo en una devolución.</summary>
    public Guid? OriginalSaleId { get; init; }

    /// <summary>Motivo que escribió el cajero al devolver.</summary>
    public string? ReturnReason { get; init; }

    public string? CashierName { get; init; }

    public Guid? CashierId { get; init; }

    /// <summary>Turno de caja al que pertenece. Una venta siempre cae dentro de un turno.</summary>
    public Guid? CashSessionId { get; init; }

    /// <summary>
    /// Tasa BCV USD congelada al cobrar, en millonésimas. El ticket la usa para la referencia
    /// en dólares y para no cambiar si se reimprime meses después.
    /// </summary>
    public long? UsdRateMicros { get; init; }

    public long? UsdRateVersion { get; init; }

    /// <summary>Vista tipada del importe. No se mapea: se compone de las dos columnas.</summary>
    public Money Total => new(TotalMinor, TotalCurrency);

    public List<SaleLine> Lines { get; init; } = [];

    public List<SalePayment> Payments { get; init; } = [];

    public static Sale Record(
        string terminalId,
        Money total,
        DateTimeOffset createdAt,
        string? cashierName = null,
        Guid? cashierId = null,
        Guid? cashSessionId = null,
        SaleKind kind = SaleKind.Sale,
        Guid? originalSaleId = null,
        string? returnReason = null,
        long? usdRateMicros = null,
        long? usdRateVersion = null) => new()
        {
            Id = Guid.CreateVersion7(),
            TerminalId = terminalId,
            TotalMinor = total.Minor,
            TotalCurrency = total.Currency,
            CreatedAt = createdAt,
            CashierName = cashierName,
            CashierId = cashierId,
            CashSessionId = cashSessionId,
            Status = SaleStatus.Completed,
            Kind = kind,
            OriginalSaleId = originalSaleId,
            ReturnReason = returnReason,
            UsdRateMicros = usdRateMicros,
            UsdRateVersion = usdRateVersion,
        };
}
