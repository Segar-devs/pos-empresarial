using Pos.Domain.Catalog;
using Pos.Domain.Common;

namespace Pos.Domain.Sales;

/// <summary>Renglón del ticket, con el precio y el impuesto congelados al momento de la venta.</summary>
public sealed record TicketLine(
    string Description,
    long QuantityMilli,
    long UnitPriceMinor,
    long TotalMinor,
    SaleUnit SaleUnit = SaleUnit.Unit,
    long DiscountMinor = 0,
    int DiscountBasisPoints = 0);

public sealed record TicketPayment(
    string MethodName,
    long AmountMinor,
    long ChangeMinor);

/// <summary>Tasa BCV aplicada a la venta, para que el ticket muestre a cuánto se cobró.</summary>
public sealed record TicketRate(
    string Source,
    decimal Rate,
    long Version);

/// <summary>
/// Documento listo para imprimir. Es independiente del formato: el mismo documento se puede
/// renderizar en pantalla, en ESC/POS o en PDF sin recalcular nada.
/// </summary>
public sealed record TicketDocument(
    string BusinessName,
    string TerminalId,
    string? CashierName,
    DateTimeOffset CreatedAt,
    Guid SaleId,
    IReadOnlyList<TicketLine> Lines,
    long NetMinor,
    long TaxMinor,
    long TotalMinor,
    IReadOnlyList<TicketPayment> Payments,
    Currency Currency,
    string? BusinessTaxId = null,
    string? BusinessAddress = null,
    string? BusinessPhone = null,
    string? Footer = null,
    IReadOnlyList<TicketRate>? Rates = null,
    long? ReferenceUsdMinor = null,
    decimal? UsdRate = null,
    SaleKind Kind = SaleKind.Sale,
    Guid? OriginalSaleId = null,
    long DiscountMinor = 0,
    string? ReturnReason = null)
{
    public long ChangeMinor => Payments.Sum(x => x.ChangeMinor);

    public bool IsReturn => Kind == SaleKind.Return;
}
