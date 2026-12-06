using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.LocalAgent.Controllers;

/// <summary>
/// Lo que ve el cliente en la segunda pantalla: el carrito en curso y el último cobro.
/// </summary>
/// <remarks>
/// <para>
/// Es de solo lectura y no revela nada que el cliente no esté viendo ya: ni costos, ni usuarios,
/// ni ajustes. Por eso no exige una sesión de cajero: la pantalla sigue mostrando el carrito
/// mientras la persona que cobra está en otra ventana (y el token de la máquina sigue siendo
/// obligatorio).
/// </para>
/// <para>
/// Después de cobrar, el carrito se vacía; durante unos segundos se devuelve la venta recién
/// cerrada para que el cliente alcance a ver el total y su vuelto.
/// </para>
/// </remarks>
[ApiController]
[Route("local/display")]
public sealed class DisplayController(
    LocalDbContext db,
    SettingsService settings,
    AgentOptions options,
    TimeProvider clock) : ControllerBase
{
    /// <summary>Cuánto tiempo queda visible la venta cobrada antes de volver al reposo.</summary>
    private static readonly TimeSpan PaidWindow = TimeSpan.FromSeconds(45);

    [HttpGet]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        var business = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);
        var quotes = await settings.GetRateQuotesAsync(cancellationToken).ConfigureAwait(false);

        decimal? usd = quotes.TryGetValue(RateSource.BcvUsd, out var quote) ? quote.Rate : null;
        var usdVersion = quotes.TryGetValue(RateSource.BcvUsd, out var q) ? q.Version : (long?)null;

        var cart = await db.Carts
            .AsNoTracking()
            .Include(x => x.Lines)
            .Where(x => x.TerminalId == options.TerminalId && x.Status == CartStatus.Open)
            .OrderByDescending(x => x.UpdatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (cart is { Lines.Count: > 0 })
        {
            return Ok(Build(
                business,
                "sale",
                cart.CustomerName,
                cart.Lines,
                null,
                [],
                cart.Currency,
                usd,
                usdVersion));
        }

        var sale = await db.Sales
            .AsNoTracking()
            .Where(x => x.TerminalId == options.TerminalId)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (sale is not null && clock.GetUtcNow() - sale.CreatedAt <= PaidWindow)
        {
            var closed = await db.Carts
                .AsNoTracking()
                .Include(x => x.Lines)
                .FirstOrDefaultAsync(x => x.CompletedSaleId == sale.Id, cancellationToken)
                .ConfigureAwait(false);

            var payments = await db.SalePayments
                .AsNoTracking()
                .Where(x => x.SaleId == sale.Id)
                .Select(x => new DisplayPayment(x.MethodName, x.AmountMinor, x.ChangeMinor))
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            return Ok(Build(
                business,
                "paid",
                closed?.CustomerName,
                closed?.Lines ?? [],
                sale.TotalMinor,
                payments,
                sale.TotalCurrency,
                usd,
                usdVersion,
                sale.Id));
        }

        return Ok(Build(
            business,
            "idle",
            null,
            [],
            0,
            [],
            Domain.Common.Currency.VES,
            usd,
            usdVersion));
    }

    private DisplayView Build(
        BusinessSettings business,
        string state,
        string? customerName,
        IReadOnlyCollection<CartLine> lines,
        long? saleTotal,
        IReadOnlyList<DisplayPayment> payments,
        Domain.Common.Currency currency,
        decimal? usdRate,
        long? usdVersion,
        Guid? saleId = null)
    {
        var ordered = lines.OrderBy(x => x.CreatedAt).ToList();
        var total = saleTotal ?? ordered.Sum(x => x.TotalMinor);

        return new DisplayView(
            business.Name,
            options.Name,
            customerName,
            currency.ToString(),
            business.DisplayCurrency.ToString(),
            state,
            ordered
                .Select(x => new DisplayLine(x.Description, x.QuantityMilli, x.UnitPriceMinor, x.TotalMinor))
                .ToList(),
            ordered.Sum(x => x.NetMinor),
            ordered.Sum(x => x.TaxMinor),
            total,
            payments,
            payments.Sum(x => x.ChangeMinor),
            usdRate,
            usdVersion,
            saleId,
            clock.GetUtcNow());
    }
}

public sealed record DisplayLine(string Description, long QuantityMilli, long UnitPriceMinor, long TotalMinor);

public sealed record DisplayPayment(string MethodName, long AmountMinor, long ChangeMinor);

/// <summary>Vista de la pantalla del cliente. Solo lectura.</summary>
public sealed record DisplayView(
    string BusinessName,
    string TerminalName,
    string? CustomerName,
    string Currency,
    string DisplayCurrency,
    string State,
    IReadOnlyList<DisplayLine> Lines,
    long NetMinor,
    long TaxMinor,
    long TotalMinor,
    IReadOnlyList<DisplayPayment> Payments,
    long ChangeMinor,
    decimal? UsdRate,
    long? UsdRateVersion,
    Guid? SaleId,
    DateTimeOffset UpdatedAt);
