using System.Data;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Domain.Payments;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;

namespace Pos.Infrastructure.Sqlite.Sales;

/// <summary>Una línea que el cajero quiere devolver, con la cantidad exacta.</summary>
public sealed record ReturnRequestLine(Guid SaleLineId, long QuantityMilli);

public sealed class ReturnNotAllowedException(string message) : Exception(message);

public sealed class ReturnQuantityException(string message) : Exception(message);

/// <summary>
/// Devoluciones totales o parciales de una venta.
/// </summary>
/// <remarks>
/// <para>
/// La devolución es un documento propio (<see cref="SaleKind.Return"/>) que apunta a la venta
/// original: así el histórico muestra ambos y los reportes restan sin reescribir lo cobrado.
/// </para>
/// <para>
/// Solo se puede devolver lo que queda de cada línea. La cantidad ya devuelta se calcula con las
/// líneas de devoluciones anteriores, dentro de la misma transacción, para que dos devoluciones
/// simultáneas no puedan pasarse del total.
/// </para>
/// </remarks>
public sealed class ReturnService(LocalDbContext db, SaleRecorder recorder, TimeProvider clock)
{
    public async Task<Sale> ReturnAsync(
        string terminalId,
        Guid saleId,
        CashierRef cashier,
        Guid? paymentMethodId,
        IReadOnlyList<ReturnRequestLine> request,
        string? reason,
        CancellationToken cancellationToken = default)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var original = await db.Sales
            .AsNoTracking()
            .FirstOrDefaultAsync(
                x => x.Id == saleId && x.TerminalId == terminalId && x.Kind == SaleKind.Sale,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ReturnNotAllowedException("La venta no existe en esta caja o no se puede devolver.");

        if (original.Status != SaleStatus.Completed)
        {
            throw new ReturnNotAllowedException("La venta ya fue anulada.");
        }

        var originalLines = await db.SaleLines
            .AsNoTracking()
            .Where(x => x.SaleId == saleId)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (originalLines.Count == 0)
        {
            throw new ReturnNotAllowedException(
                "Esta venta es anterior al historial detallado y no se puede devolver por línea.");
        }

        if (request.Count == 0)
        {
            throw new ReturnQuantityException("Indica al menos un producto para devolver.");
        }

        var requested = request
            .GroupBy(x => x.SaleLineId)
            .Select(g => new ReturnRequestLine(g.Key, g.Sum(x => x.QuantityMilli)))
            .ToList();

        var returned = await db.SaleLines
            .AsNoTracking()
            .Where(x => x.OriginalSaleLineId != null && requested.Select(r => r.SaleLineId).Contains(x.OriginalSaleLineId!.Value))
            .GroupBy(x => x.OriginalSaleLineId!.Value)
            .Select(g => new { LineId = g.Key, Quantity = g.Sum(x => x.QuantityMilli) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var currency = original.TotalCurrency;
        var now = clock.GetUtcNow();
        var lines = new List<SaleLineInput>();
        long total = 0;

        foreach (var item in requested)
        {
            if (item.QuantityMilli <= 0)
            {
                throw new ReturnQuantityException("La cantidad a devolver debe ser mayor que cero.");
            }

            var line = originalLines.FirstOrDefault(x => x.Id == item.SaleLineId)
                       ?? throw new ReturnQuantityException("Una de las líneas no pertenece a esa venta.");

            var yaDevuelto = returned.FirstOrDefault(x => x.LineId == line.Id)?.Quantity ?? 0;
            var disponible = line.QuantityMilli - yaDevuelto;

            if (item.QuantityMilli > disponible)
            {
                throw new ReturnQuantityException(
                    disponible <= 0
                        ? $"'{line.Description}' ya fue devuelto por completo."
                        : $"De '{line.Description}' solo quedan {disponible / 1000m:0.###} sin devolver.");
            }

            var pricing = Pricing.Compute(
                new Money(line.UnitPriceMinor, currency),
                new Quantity(item.QuantityMilli),
                line.TaxRateBp / 10_000m,
                line.PricesIncludeTax,
                line.DiscountBasisPoints);

            lines.Add(new SaleLineInput(
                line.ProductVariantId,
                line.Description,
                item.QuantityMilli,
                line.UnitPriceMinor,
                line.DiscountBasisPoints,
                pricing.DiscountMinor,
                line.SaleUnit,
                line.TaxRateBp,
                line.PricesIncludeTax,
                pricing.NetMinor,
                pricing.TaxMinor,
                pricing.TotalMinor,
                line.RateSource,
                line.RateMicros,
                line.RateVersion,
                line.Id));

            total += pricing.TotalMinor;
        }

        // El dinero sale de la gaveta: sin turno abierto no se puede devolver en efectivo.
        var session = await db.CashSessions
            .Include(x => x.Movements)
            .Where(x => x.TerminalId == terminalId && x.Status == CashSessionStatus.Open)
            .OrderByDescending(x => x.OpenedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? throw new NoOpenShiftException();

        var method = await ResolveMethodAsync(paymentMethodId, currency, cancellationToken).ConfigureAwait(false);

        var intent = new PaymentIntent(
            method.Id,
            method.Code,
            method.Name,
            total,
            0,
            currency,
            null,
            method.AffectsDrawer);

        var sale = await recorder
            .RecordWithinTransactionAsync(
                terminalId,
                new Money(total, currency),
                total > 0 ? [intent] : [],
                cashier,
                session.Id,
                lines,
                SaleKind.Return,
                saleId,
                NormalizarMotivo(reason),
                cancellationToken)
            .ConfigureAwait(false);

        if (method.AffectsDrawer && total > 0)
        {
            db.CashMovements.Add(new CashMovement
            {
                Id = Guid.CreateVersion7(),
                SessionId = session.Id,
                Kind = CashMovementKind.Return,
                AmountMinor = -total,
                Currency = currency,
                Reference = sale.Id.ToString(),
                Reason = $"Devolución de {saleId.ToString("N")[..8].ToUpperInvariant()}",
                UserId = cashier.Id,
                UserName = cashier.Name,
                CreatedAt = now,
            });
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return sale;
    }

    private async Task<PaymentMethod> ResolveMethodAsync(
        Guid? methodId,
        Currency currency,
        CancellationToken cancellationToken)
    {
        if (methodId is { } id)
        {
            return await db.PaymentMethods
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Id == id && x.IsActive && x.Currency == currency, cancellationToken)
                .ConfigureAwait(false)
                ?? throw new ReturnNotAllowedException("El medio de pago elegido no sirve para esta devolución.");
        }

        // Sin elección: se devuelve por el mismo medio en efectivo, que es el caso normal.
        return await db.PaymentMethods
            .AsNoTracking()
            .Where(x => x.IsActive && x.Currency == currency)
            .OrderByDescending(x => x.AffectsDrawer)
            .ThenBy(x => x.SortOrder)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? throw new ReturnNotAllowedException("No hay un medio de pago activo para devolver.");
    }

    private static string? NormalizarMotivo(string? reason)
    {
        var text = reason?.Trim();

        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        return text.Length <= 200 ? text : text[..200];
    }
}
