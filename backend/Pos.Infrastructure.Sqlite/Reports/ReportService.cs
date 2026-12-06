using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Reports;

public sealed record DayReport(
    DateOnly Date,
    int SalesCount,
    long TotalMinor,
    long AverageTicketMinor,
    IReadOnlyList<MethodTotal> ByMethod,
    IReadOnlyList<CashierTotal> ByCashier,
    IReadOnlyList<ProductTotal> TopProducts,
    int ReturnsCount = 0,
    long ReturnsTotalMinor = 0);

public sealed record MethodTotal(string MethodName, long TotalMinor, int Count);

public sealed record CashierTotal(string? CashierName, long TotalMinor, int Count);

public sealed record ProductTotal(string Description, long QuantityMilli, long TotalMinor);

public sealed record ShiftReport(
    Guid SessionId,
    string Status,
    int SalesCount,
    long SalesTotalMinor,
    long ExpectedCashMinor,
    long CashSalesMinor,
    int ReturnsCount = 0,
    long ReturnsTotalMinor = 0);

/// <summary>
/// Reportes del día y del turno. Se calculan sobre las ventas locales, así que funcionan sin
/// conexión y cuadran con lo que el cajero vio en pantalla.
/// </summary>
/// <remarks>
/// Una devolución no borra la venta: entra como documento aparte y resta. Por eso el total del
/// día es <c>ventas − devoluciones</c> y el conteo de ventas no incluye las devoluciones.
/// </remarks>
public sealed class ReportService(LocalDbContext db)
{
    public async Task<DayReport> DayAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var (start, end) = RangoLocal(date);

        var sales = await db.Sales
            .AsNoTracking()
            .Where(x => x.CreatedAt >= start && x.CreatedAt < end && x.Status == SaleStatus.Completed)
            .Select(x => new { x.Id, x.TotalMinor, x.CashierName, x.Kind })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ventas = sales.Where(x => x.Kind == SaleKind.Sale).ToList();
        var devoluciones = sales.Where(x => x.Kind == SaleKind.Return).ToList();

        var total = ventas.Sum(x => x.TotalMinor) - devoluciones.Sum(x => x.TotalMinor);

        var byMethodRows = await (
                from payment in db.SalePayments.AsNoTracking()
                join sale in db.Sales.AsNoTracking() on payment.SaleId equals sale.Id
                where sale.CreatedAt >= start && sale.CreatedAt < end && sale.Status == SaleStatus.Completed
                group payment by new { payment.MethodName, sale.Kind }
                into grouped
                select new
                {
                    grouped.Key.MethodName,
                    grouped.Key.Kind,
                    Total = grouped.Sum(x => x.AmountMinor),
                    Count = grouped.Count(),
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var byMethod = byMethodRows
            .GroupBy(x => x.MethodName)
            .Select(g => new MethodTotal(
                g.Key,
                g.Sum(x => x.Kind == SaleKind.Return ? -x.Total : x.Total),
                g.Sum(x => x.Count)))
            .OrderByDescending(x => x.TotalMinor)
            .ToList();

        var byCashier = ventas
            .GroupBy(x => x.CashierName)
            .Select(g => new CashierTotal(g.Key, g.Sum(x => x.TotalMinor), g.Count()))
            .OrderByDescending(x => x.TotalMinor)
            .ToList();

        var topRows = await (
                from line in db.SaleLines.AsNoTracking()
                join sale in db.Sales.AsNoTracking() on line.SaleId equals sale.Id
                where sale.CreatedAt >= start && sale.CreatedAt < end && sale.Status == SaleStatus.Completed
                group line by new { line.Description, sale.Kind }
                into grouped
                select new
                {
                    grouped.Key.Description,
                    grouped.Key.Kind,
                    Quantity = grouped.Sum(x => x.QuantityMilli),
                    Total = grouped.Sum(x => x.TotalMinor),
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        // Ventas anteriores a la tabla de líneas: se usa el carrito completado que las respaldaba.
        var oldTopRows = await (
                from sale in db.Sales.AsNoTracking()
                join cart in db.Carts.AsNoTracking() on sale.Id equals cart.CompletedSaleId
                join line in db.CartLines.AsNoTracking() on cart.Id equals line.CartId
                where sale.CreatedAt >= start && sale.CreatedAt < end
                      && sale.Status == SaleStatus.Completed
                      && !db.SaleLines.Any(sl => sl.SaleId == sale.Id)
                group line by line.Description
                into grouped
                select new
                {
                    Description = grouped.Key,
                    Quantity = grouped.Sum(x => x.QuantityMilli),
                    Total = grouped.Sum(x => x.TotalMinor),
                })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var topByDescription = topRows
            .GroupBy(x => x.Description)
            .ToDictionary(
                g => g.Key,
                g => new ProductTotal(
                    g.Key,
                    g.Sum(x => x.Kind == SaleKind.Return ? -x.Quantity : x.Quantity),
                    g.Sum(x => x.Kind == SaleKind.Return ? -x.Total : x.Total)));

        foreach (var row in oldTopRows)
        {
            if (topByDescription.TryGetValue(row.Description, out var existing))
            {
                topByDescription[row.Description] = existing with
                {
                    QuantityMilli = existing.QuantityMilli + row.Quantity,
                    TotalMinor = existing.TotalMinor + row.Total,
                };
            }
            else
            {
                topByDescription[row.Description] = new ProductTotal(row.Description, row.Quantity, row.Total);
            }
        }

        var topProducts = topByDescription.Values
            .Where(x => x.QuantityMilli > 0)
            .OrderByDescending(x => x.TotalMinor)
            .Take(10)
            .ToList();

        return new DayReport(
            date,
            ventas.Count,
            total,
            ventas.Count == 0 ? 0 : ventas.Sum(x => x.TotalMinor) / ventas.Count,
            byMethod,
            byCashier,
            topProducts,
            devoluciones.Count,
            devoluciones.Sum(x => x.TotalMinor));
    }

    public async Task<ShiftReport> ShiftAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        var session = await db.CashSessions
            .AsNoTracking()
            .Include(x => x.Movements)
            .FirstOrDefaultAsync(x => x.Id == sessionId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException("El turno no existe.");

        var sales = await db.Sales
            .AsNoTracking()
            .Where(x => x.CashSessionId == sessionId && x.Status == SaleStatus.Completed)
            .Select(x => new { x.Kind, x.TotalMinor })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ventas = sales.Where(x => x.Kind == SaleKind.Sale).ToList();
        var devoluciones = sales.Where(x => x.Kind == SaleKind.Return).ToList();

        return new ShiftReport(
            session.Id,
            session.Status.ToString(),
            ventas.Count,
            ventas.Sum(x => x.TotalMinor),
            session.ExpectedCashMinor,
            session.CashSalesMinor,
            devoluciones.Count,
            devoluciones.Sum(x => x.TotalMinor));
    }

    /// <summary>
    /// Convierte un día local en un rango UTC. El corte de caja es del negocio, no del servidor.
    /// </summary>
    private static (DateTimeOffset From, DateTimeOffset To) RangoLocal(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
        var from = new DateTimeOffset(local);
        var to = from.AddDays(1);

        return (from, to);
    }
}
