using Microsoft.EntityFrameworkCore;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Sales;

/// <summary>Fila del historial de ventas.</summary>
public sealed record SaleRow(
    Guid SaleId,
    string Number,
    long TotalMinor,
    string Currency,
    DateTimeOffset CreatedAt,
    string Status,
    string Kind,
    string? CashierName,
    Guid? OriginalSaleId,
    long ReturnedTotalMinor);

public sealed record SaleDetailLine(
    Guid SaleLineId,
    string Description,
    long QuantityMilli,
    long UnitPriceMinor,
    long DiscountMinor,
    int DiscountBasisPoints,
    long NetMinor,
    long TaxMinor,
    long TotalMinor,
    string SaleUnit,
    long ReturnedQuantityMilli);

public sealed record SaleDetailPayment(
    string MethodName,
    long AmountMinor,
    long ChangeMinor,
    string? Reference);

public sealed record SaleDetail(
    SaleRow Sale,
    IReadOnlyList<SaleDetailLine> Lines,
    IReadOnlyList<SaleDetailPayment> Payments,
    string? ReturnReason);

/// <summary>
/// Consultas de ventas para el historial y las devoluciones. Es de solo lectura: no cobra ni
/// modifica nada.
/// </summary>
public sealed class SalesQueryService(LocalDbContext db)
{
    public async Task<IReadOnlyList<SaleRow>> ListAsync(
        string terminalId,
        DateOnly? date,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = db.Sales
            .AsNoTracking()
            .Where(x => x.TerminalId == terminalId);

        if (date is { } day)
        {
            var from = InicioLocal(day);
            var to = from.AddDays(1);

            query = query.Where(x => x.CreatedAt >= from && x.CreatedAt < to);
        }

        var sales = await query
            .OrderByDescending(x => x.CreatedAt)
            .Take(Math.Clamp(limit, 1, 200))
            .Select(x => new
            {
                x.Id,
                x.TotalMinor,
                x.TotalCurrency,
                x.CreatedAt,
                x.Status,
                x.Kind,
                x.CashierName,
                x.OriginalSaleId,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var ids = sales.Select(x => x.Id).ToList();

        var returned = await db.Sales
            .AsNoTracking()
            .Where(x => x.Kind == SaleKind.Return && x.OriginalSaleId != null && ids.Contains(x.OriginalSaleId!.Value))
            .GroupBy(x => x.OriginalSaleId!.Value)
            .Select(g => new { SaleId = g.Key, Total = g.Sum(x => x.TotalMinor) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return sales
            .Select(x => new SaleRow(
                x.Id,
                Numero(x.Id),
                x.TotalMinor,
                x.TotalCurrency.ToString(),
                x.CreatedAt,
                x.Status.ToString(),
                x.Kind.ToString(),
                x.CashierName,
                x.OriginalSaleId,
                x.Kind == SaleKind.Sale
                    ? returned.FirstOrDefault(r => r.SaleId == x.Id)?.Total ?? 0
                    : 0))
            .ToList();
    }

    public async Task<SaleDetail> GetAsync(
        string terminalId,
        Guid saleId,
        CancellationToken cancellationToken)
    {
        var sale = await db.Sales
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == saleId && x.TerminalId == terminalId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new KeyNotFoundException("La venta no existe en esta caja.");

        var lines = await db.SaleLines
            .AsNoTracking()
            .Where(x => x.SaleId == saleId)
            .OrderBy(x => x.CreatedAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var lineIds = lines.Select(x => x.Id).ToList();

        var returned = await db.SaleLines
            .AsNoTracking()
            .Where(x => x.OriginalSaleLineId != null && lineIds.Contains(x.OriginalSaleLineId!.Value))
            .GroupBy(x => x.OriginalSaleLineId!.Value)
            .Select(g => new { LineId = g.Key, Quantity = g.Sum(x => x.QuantityMilli) })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var payments = await db.SalePayments
            .AsNoTracking()
            .Where(x => x.SaleId == saleId)
            .Select(x => new SaleDetailPayment(x.MethodName, x.AmountMinor, x.ChangeMinor, x.Reference))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var returnedTotal = await db.Sales
            .AsNoTracking()
            .Where(x => x.Kind == SaleKind.Return && x.OriginalSaleId == saleId)
            .SumAsync(x => (long?)x.TotalMinor, cancellationToken)
            .ConfigureAwait(false) ?? 0;

        var row = new SaleRow(
            sale.Id,
            Numero(sale.Id),
            sale.TotalMinor,
            sale.TotalCurrency.ToString(),
            sale.CreatedAt,
            sale.Status.ToString(),
            sale.Kind.ToString(),
            sale.CashierName,
            sale.OriginalSaleId,
            returnedTotal);

        return new SaleDetail(
            row,
            lines.Select(x => new SaleDetailLine(
                x.Id,
                x.Description,
                x.QuantityMilli,
                x.UnitPriceMinor,
                x.DiscountMinor,
                x.DiscountBasisPoints,
                x.NetMinor,
                x.TaxMinor,
                x.TotalMinor,
                x.SaleUnit.ToString(),
                returned.FirstOrDefault(r => r.LineId == x.Id)?.Quantity ?? 0)).ToList(),
            payments,
            sale.ReturnReason);
    }

    /// <summary>Número corto que el cliente ve en el ticket: 01A1FC57.</summary>
    public static string Numero(Guid saleId) =>
        saleId.ToString("N")[..8].ToUpperInvariant();

    private static DateTimeOffset InicioLocal(DateOnly date)
    {
        var local = date.ToDateTime(TimeOnly.MinValue, DateTimeKind.Local);
        return new DateTimeOffset(local);
    }
}
