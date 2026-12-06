using System.Data;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Pos.Contracts.Sync.Events;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;

namespace Pos.Infrastructure.Sqlite.Sales;

/// <summary>
/// Datos de una línea que se copia a la venta. Se arma desde el carrito al cobrar o desde la
/// venta original al devolver.
/// </summary>
public sealed record SaleLineInput(
    Guid? ProductVariantId,
    string Description,
    long QuantityMilli,
    long UnitPriceMinor,
    int DiscountBasisPoints,
    long DiscountMinor,
    Pos.Domain.Catalog.SaleUnit SaleUnit,
    int TaxRateBp,
    bool PricesIncludeTax,
    long NetMinor,
    long TaxMinor,
    long TotalMinor,
    string? RateSource,
    long? RateMicros,
    long? RateVersion,
    Guid? OriginalSaleLineId = null);

/// <summary>
/// Registra una venta, sus líneas, sus pagos y su evento de Outbox <b>en la misma transacción</b>.
/// </summary>
/// <remarks>
/// Esta es la garantía central del diseño offline: o existe la venta con sus pagos y el evento,
/// o no existe ninguno. Un corte de energía a mitad de camino no puede producir una venta sin
/// evento (se perdería en la sincronización) ni un evento sin venta (el servidor consolidaría
/// algo que nunca ocurrió).
/// </remarks>
public sealed class SaleRecorder(LocalDbContext db, TimeProvider clock)
{
    public async Task<Sale> RecordAsync(
        string terminalId,
        Money total,
        IReadOnlyList<PaymentIntent> payments,
        CashierRef cashier,
        Guid? cashSessionId = null,
        CancellationToken cancellationToken = default)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var sale = await RecordWithinTransactionAsync(terminalId, total, payments, cashier, cashSessionId, cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return sale;
    }

    /// <summary>
    /// Registra la venta sin abrir transacción propia.
    /// </summary>
    /// <remarks>
    /// Lo usa el cobro del carrito para marcar el carrito como completado y crear la venta de
    /// forma atómica: si no se puede marcar el carrito, la venta no existe.
    /// </remarks>
    public async Task<Sale> RecordWithinTransactionAsync(
        string terminalId,
        Money total,
        IReadOnlyList<PaymentIntent> payments,
        CashierRef cashier,
        Guid? cashSessionId = null,
        IReadOnlyList<SaleLineInput>? lines = null,
        SaleKind kind = SaleKind.Sale,
        Guid? originalSaleId = null,
        string? returnReason = null,
        CancellationToken cancellationToken = default)
    {
        var sequence = (await db.Outbox.MaxAsync(x => (long?)x.Sequence, cancellationToken)
                        .ConfigureAwait(false) ?? 0) + 1;

        // La tasa del dólar se congela en la venta: reimprimir el ticket no puede cambiar la
        // referencia en USD aunque el BCV publique otra tasa mañana.
        var usd = await db.ExchangeRates
            .AsNoTracking()
            .Where(x => x.Source == RateSource.BcvUsd)
            .OrderByDescending(x => x.Version)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        long? usdRateMicros = usd is null
            ? null
            : (long)decimal.Round(usd.Rate * 1_000_000m, 0, MidpointRounding.AwayFromZero);

        var sale = Sale.Record(
            terminalId,
            total,
            clock.GetUtcNow(),
            cashier.Name,
            cashier.Id,
            cashSessionId,
            kind,
            originalSaleId,
            returnReason,
            usdRateMicros,
            usd?.Version);

        db.Sales.Add(sale);

        foreach (var line in lines ?? [])
        {
            db.SaleLines.Add(new SaleLine
            {
                Id = Guid.CreateVersion7(),
                SaleId = sale.Id,
                ProductVariantId = line.ProductVariantId,
                Description = line.Description,
                QuantityMilli = line.QuantityMilli,
                UnitPriceMinor = line.UnitPriceMinor,
                DiscountBasisPoints = line.DiscountBasisPoints,
                DiscountMinor = line.DiscountMinor,
                SaleUnit = line.SaleUnit,
                TaxRateBp = line.TaxRateBp,
                PricesIncludeTax = line.PricesIncludeTax,
                NetMinor = line.NetMinor,
                TaxMinor = line.TaxMinor,
                TotalMinor = line.TotalMinor,
                RateSource = line.RateSource,
                RateMicros = line.RateMicros,
                RateVersion = line.RateVersion,
                OriginalSaleLineId = line.OriginalSaleLineId,
                CreatedAt = sale.CreatedAt,
            });
        }

        foreach (var payment in payments)
        {
            // Se añaden al DbSet, no a la navegación: EF las engancha por fixup y añadirlas a
            // ambos lados las duplicaría.
            db.SalePayments.Add(new SalePayment
            {
                Id = Guid.CreateVersion7(),
                SaleId = sale.Id,
                PaymentMethodId = payment.MethodId,
                MethodCode = payment.MethodCode,
                MethodName = payment.MethodName,
                AmountMinor = payment.AmountMinor,
                ChangeMinor = payment.ChangeMinor,
                Currency = payment.Currency,
                Reference = payment.Reference,
            });
        }

        var isReturn = kind == SaleKind.Return;

        object payload = isReturn
            ? new SaleReturnedPayload
            {
                ReturnSaleId = sale.Id,
                OriginalSaleId = originalSaleId ?? Guid.Empty,
                TerminalId = sale.TerminalId,
                TotalMinor = sale.TotalMinor,
                Currency = sale.TotalCurrency.ToString(),
                CreatedAt = sale.CreatedAt,
                CashierName = sale.CashierName,
                Reason = sale.ReturnReason,
                Payments = MapPayments(payments),
                Lines = (lines ?? [])
                    .Select(x => new SaleReturnedLinePayload
                    {
                        OriginalSaleLineId = x.OriginalSaleLineId,
                        Description = x.Description,
                        QuantityMilli = x.QuantityMilli,
                        TotalMinor = x.TotalMinor,
                    })
                    .ToList(),
            }
            : new SaleRegisteredPayload
            {
                SaleId = sale.Id,
                TerminalId = sale.TerminalId,
                TotalMinor = sale.TotalMinor,
                Currency = sale.TotalCurrency.ToString(),
                CreatedAt = sale.CreatedAt,
                CashierName = sale.CashierName,
                Payments = MapPayments(payments),
            };

        db.Outbox.Add(new OutboxMessage
        {
            EventId = Guid.CreateVersion7(),
            Sequence = sequence,
            Type = isReturn ? SyncEventTypes.SaleReturned : SyncEventTypes.SaleRegistered,
            AggregateId = sale.Id.ToString(),
            SchemaVersion = isReturn ? 1 : 2,
            Payload = JsonSerializer.Serialize(payload),
            OccurredAtLocal = sale.CreatedAt,
            Status = OutboxStatus.Pending,
        });

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return sale;
    }

    private static List<SalePaymentPayload> MapPayments(IReadOnlyList<PaymentIntent> payments) =>
        payments
            .Select(p => new SalePaymentPayload
            {
                MethodCode = p.MethodCode,
                MethodName = p.MethodName,
                AmountMinor = p.AmountMinor,
                ChangeMinor = p.ChangeMinor,
                Currency = p.Currency.ToString(),
                Reference = p.Reference,
            })
            .ToList();
}
