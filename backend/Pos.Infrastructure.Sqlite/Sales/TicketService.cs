using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Sales;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.Infrastructure.Sqlite.Sales;

/// <summary>Arma el documento del ticket a partir de la venta guardada.</summary>
/// <remarks>
/// Los datos del negocio salen de los ajustes y no de la configuración del proceso, así que
/// cambiar el nombre, el RIF o el pie del ticket no exige reiniciar el agente. Las líneas salen
/// de la venta, no del carrito: el ticket se puede reimprimir años después.
/// </remarks>
public sealed class TicketService(LocalDbContext db, SettingsService settings)
{
    public async Task<Domain.Sales.TicketDocument> BuildAsync(Guid saleId, CancellationToken cancellationToken)
    {
        var sale = await db.Sales
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == saleId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException("La venta no existe.");

        var business = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        var saleLines = await db.SaleLines
            .AsNoTracking()
            .Where(x => x.SaleId == saleId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Ventas anteriores a la tabla de líneas: se reconstruyen desde el carrito completado.
        var fallback = saleLines.Count == 0
            ? await db.Carts
                .AsNoTracking()
                .Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.CompletedSaleId == saleId, cancellationToken)
                .ConfigureAwait(false)
            : null;

        var lines = saleLines
            .Select(x => new Domain.Sales.TicketLine(
                x.Description,
                x.QuantityMilli,
                x.UnitPriceMinor,
                x.TotalMinor,
                x.SaleUnit,
                x.DiscountMinor,
                x.DiscountBasisPoints))
            .ToList();

        long net;
        long tax;
        long discount;

        if (saleLines.Count > 0)
        {
            net = saleLines.Sum(x => x.NetMinor);
            tax = saleLines.Sum(x => x.TaxMinor);
            discount = saleLines.Sum(x => x.DiscountMinor);
        }
        else if (fallback is not null)
        {
            var cartLines = fallback.Lines.OrderBy(x => x.CreatedAt).ToList();

            lines = cartLines
                .Select(x => new Domain.Sales.TicketLine(
                    x.Description,
                    x.QuantityMilli,
                    x.UnitPriceMinor,
                    x.TotalMinor,
                    x.SaleUnit,
                    x.DiscountMinor,
                    x.DiscountBasisPoints))
                .ToList();

            net = cartLines.Sum(x => x.NetMinor);
            tax = cartLines.Sum(x => x.TaxMinor);
            discount = cartLines.Sum(x => x.DiscountMinor);
        }
        else
        {
            // Venta directa sin líneas (atajos o pruebas): una línea con el total, sin desglose.
            lines.Add(new Domain.Sales.TicketLine("Venta", 1000, sale.TotalMinor, sale.TotalMinor));
            net = sale.TotalMinor;
            tax = 0;
            discount = 0;
        }

        var payments = await db.SalePayments
            .AsNoTracking()
            .Where(x => x.SaleId == saleId)
            .Select(x => new Domain.Sales.TicketPayment(x.MethodName, x.AmountMinor, x.ChangeMinor))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Solo las tasas que realmente se usaron: un catálogo mixto puede tener dos.
        var rates = saleLines
            .Where(x => x.RateSource is not null && x.RateMicros is not null)
            .GroupBy(x => new { x.RateSource, x.RateMicros, x.RateVersion })
            .Select(group => new Domain.Sales.TicketRate(
                group.Key.RateSource!,
                group.Key.RateMicros!.Value / 1_000_000m,
                group.Key.RateVersion ?? 0))
            .ToList();

        // Referencia en dólares del total: el ticket la lleva siempre que haya tasa, sin importar
        // cómo se muestre la pantalla. La tasa queda congelada en la venta: reimprimir un ticket
        // de la semana pasada no puede cambiar el importe en dólares.
        long? referenceUsdMinor = null;
        decimal? usdRate = null;
        long usdVersion = 0;

        if (sale.UsdRateMicros is > 0)
        {
            usdRate = sale.UsdRateMicros.Value / 1_000_000m;
            usdVersion = sale.UsdRateVersion ?? 0;
        }
        else
        {
            // Ventas anteriores a la tasa congelada: se usa la vigente como respaldo.
            var quotes = await settings.GetRateQuotesAsync(cancellationToken).ConfigureAwait(false);

            if (quotes.TryGetValue(RateSource.BcvUsd, out var quote) && quote.Rate > 0m)
            {
                usdRate = quote.Rate;
                usdVersion = quote.Version;
            }
        }

        if (usdRate is > 0m)
        {
            referenceUsdMinor = (long)decimal.Round(
                sale.TotalMinor / usdRate.Value,
                0,
                MidpointRounding.AwayFromZero);

            // Si ninguna línea usó la tasa, se imprime igual: sin la tasa la referencia no se explica.
            if (rates.All(x => x.Source != nameof(RateSource.BcvUsd)))
            {
                rates.Add(new Domain.Sales.TicketRate(nameof(RateSource.BcvUsd), usdRate.Value, usdVersion));
            }
        }

        return new Domain.Sales.TicketDocument(
            business.Name,
            sale.TerminalId,
            sale.CashierName,
            sale.CreatedAt,
            sale.Id,
            lines,
            net,
            tax,
            sale.TotalMinor,
            payments,
            sale.TotalCurrency,
            business.TaxId,
            business.Address,
            business.Phone,
            business.TicketFooter,
            rates,
            referenceUsdMinor,
            usdRate,
            sale.Kind,
            sale.OriginalSaleId,
            discount,
            sale.ReturnReason);
    }

    /// <summary>Cierre del turno con lo que hace falta para firmar la entrega de la gaveta.</summary>
    public async Task<Domain.Sales.ShiftCloseDocument> BuildShiftCloseAsync(
        Guid sessionId,
        CancellationToken cancellationToken)
    {
        var session = await db.CashSessions
            .AsNoTracking()
            .Include(x => x.Movements)
            .FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException("El turno no existe.");

        var business = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        var sales = await db.Sales
            .AsNoTracking()
            .Where(x => x.CashSessionId == sessionId && x.Status == SaleStatus.Completed)
            .Select(x => new { x.Kind, x.TotalMinor })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ventas = sales.Where(x => x.Kind == SaleKind.Sale).ToList();
        var devoluciones = sales.Where(x => x.Kind == SaleKind.Return).ToList();

        return new Domain.Sales.ShiftCloseDocument(
            business.Name,
            business.TaxId,
            session.TerminalId,
            session.Id,
            session.OpenedByName,
            session.ClosedByName,
            session.OpenedAt,
            session.ClosedAt,
            session.OpeningFloatMinor,
            session.CashSalesMinor,
            session.CashReturnsMinor,
            session.WithdrawalsMinor,
            session.DepositsMinor,
            session.ExpectedCashMinor,
            session.CountedMinor,
            session.DifferenceMinor,
            ventas.Count,
            ventas.Sum(x => x.TotalMinor),
            devoluciones.Count,
            devoluciones.Sum(x => x.TotalMinor),
            session.Notes,
            session.Currency);
    }
}
