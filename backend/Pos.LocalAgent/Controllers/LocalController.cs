using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Domain.Payments;
using Pos.Domain.Sales;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.Infrastructure.Sqlite.Settings;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

/// <summary>API que consume Electron. Solo loopback y con token.</summary>
[ApiController]
[Route("local")]
public sealed class LocalController(
    AgentOptions options,
    LocalDbContext db,
    SaleRecorder recorder,
    CartService carts,
    CatalogService catalog,
    SettingsService settings,
    SalesQueryService sales,
    Pos.Hardware.Printing.PrinterService printer,
    Pos.Hardware.Scale.ScaleService scale,
    AgentRuntimeState state,
    TimeProvider clock) : ControllerBase
{
    /// <summary>Estado del agente: conexión, pendientes y último error.</summary>
    [HttpGet("health")]
    public async Task<IActionResult> HealthAsync(CancellationToken cancellationToken)
    {
        var pending = await db.Outbox
            .CountAsync(x => x.Status == OutboxStatus.Pending, cancellationToken);

        var syncState = await db.SyncState
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == SyncStateRecord.SingletonId, cancellationToken);

        var oldestPending = await db.Outbox
            .Where(x => x.Status == OutboxStatus.Pending)
            .OrderBy(x => x.OccurredAtLocal)
            .Select(x => (long?)x.OccurredAtLocal.ToUnixTimeMilliseconds())
            .FirstOrDefaultAsync(cancellationToken);

        var business = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);
        var quotes = await settings.GetRateQuotesAsync(cancellationToken).ConfigureAwait(false);

        decimal? usdRate = quotes.TryGetValue(RateSource.BcvUsd, out var usdQuote) ? usdQuote.Rate : null;

        return Ok(new
        {
            terminalId = options.TerminalId,
            name = options.Name,
            online = state.IsOnline,
            offlineHours = Math.Round(state.OfflineHours, 2),
            requiresAttention = state.RequiresAttention,
            pendingEvents = pending,
            lastAckedSequence = syncState?.LastAckedSequence ?? 0,
            lastSyncAt = syncState?.LastSyncAt,
            clockDriftSeconds = syncState?.ClockDriftSeconds ?? 0,
            oldestPendingAt = oldestPending is null
                ? (DateTimeOffset?)null
                : DateTimeOffset.FromUnixTimeMilliseconds(oldestPending.Value),
            lastError = state.LastError,
            pricesIncludeTax = business.PricesIncludeTax,
            businessName = business.Name,
            displayCurrency = business.DisplayCurrency.ToString(),
            cartCurrency = business.CartCurrency.ToString(),
            printerEnabled = printer.Enabled,
            scaleEnabled = scale.Enabled,
            usdRate,
            serverTime = clock.GetUtcNow(),
        });
    }

    // ------------------------------------------------------------------ catálogo

    [HttpGet("catalog")]
    public async Task<IActionResult> CatalogAsync(
        [FromQuery] string? search,
        [FromQuery] Guid? categoryId,
        [FromQuery] int limit = 60,
        CancellationToken cancellationToken = default)
    {
        var items = await catalog.SearchAsync(search, categoryId, limit, cancellationToken);
        return Ok(items);
    }

    [HttpGet("catalog/categories")]
    public async Task<IActionResult> CategoriesAsync(CancellationToken cancellationToken)
        => Ok(await catalog.GetCategoriesAsync(cancellationToken));

    // -------------------------------------------------------------- medios de pago

    [HttpGet("payments")]
    public async Task<IActionResult> PaymentMethodsAsync(CancellationToken cancellationToken)
    {
        var methods = await db.PaymentMethods
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken);

        return Ok(methods.Select(x => new PaymentMethodView(
            x.Id,
            x.Code,
            x.Name,
            x.Currency.ToString(),
            x.Kind.ToString(),
            x.AffectsDrawer,
            x.RequiresReference,
            x.OfflinePolicy.ToString(),
            x.OfflinePolicy == OfflinePolicy.OnlineOnly && !state.IsOnline)));
    }

    // ------------------------------------------------------------------ carrito

    /// <summary>Carrito activo. Si no hay, devuelve uno vacío sin crearlo.</summary>
    [HttpGet("cart")]
    public async Task<IActionResult> GetCartAsync(CancellationToken cancellationToken)
    {
        var cart = await carts.GetAsync(options.TerminalId, cancellationToken);
        return Ok(ToView(cart));
    }

    /// <summary>
    /// Agrega al carrito. Con <c>variantId</c> cobra una presentación del catálogo; con
    /// <c>amountMinor</c> agrega una línea de importe libre.
    /// </summary>
    [HttpPost("cart/lines")]
    public async Task<IActionResult> AddLineAsync(
        [FromBody] AddLineRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            if (request.VariantId is { } variantId)
            {
                var cart = await carts
                    .AddVariantAsync(options.TerminalId, variantId, request.QuantityMilli ?? Quantity.Scale, cancellationToken)
                    .ConfigureAwait(false);

                return Ok(ToView(cart));
            }

            if (request.AmountMinor is not { } amountMinor)
            {
                return ValidationProblem("Indicar 'variantId' o 'amountMinor'.");
            }

            if (!Enum.TryParse<Currency>(request.Currency ?? "VES", ignoreCase: true, out var currency))
            {
                return ValidationProblem($"Moneda no soportada: '{request.Currency}'.");
            }

            var freeCart = await carts
                .AddFreeAmountAsync(options.TerminalId, currency, amountMinor, request.Description ?? "Importe libre", cancellationToken)
                .ConfigureAwait(false);

            return Ok(ToView(freeCart));
        }
        catch (VariantNotFoundException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "variante_no_encontrada",
                detail: ex.Message);
        }
        catch (CartCurrencyMismatchException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "moneda_distinta",
                detail: ex.Message);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return ValidationProblem(ex.Message);
        }
    }

    [HttpDelete("cart/lines/{lineId:guid}")]
    public async Task<IActionResult> RemoveLineAsync(Guid lineId, CancellationToken cancellationToken)
    {
        var cart = await carts.RemoveLineAsync(options.TerminalId, lineId, cancellationToken);
        return cart is null ? NotFound() : Ok(ToView(cart));
    }

    [HttpDelete("cart")]
    public async Task<IActionResult> ClearCartAsync(CancellationToken cancellationToken)
    {
        await carts.ClearAsync(options.TerminalId, cancellationToken);
        return Ok(ToView(null));
    }

    /// <summary>Cantidad y descuento de una línea: los dos ajustes que el cajero corrige en mostrador.</summary>
    [HttpPatch("cart/lines/{lineId:guid}")]
    public async Task<IActionResult> UpdateLineAsync(
        Guid lineId,
        [FromBody] UpdateLineRequest request,
        CancellationToken cancellationToken)
    {
        if (request.QuantityMilli is null && request.DiscountBasisPoints is null)
        {
            return ValidationProblem("Indicar 'quantityMilli' o 'discountBasisPoints'.");
        }

        if (request.QuantityMilli is { } requestedQuantity &&
            (requestedQuantity <= 0 || requestedQuantity > CartService.MaxQuantityMilli))
        {
            return ValidationProblem("La cantidad no es válida.");
        }

        if (request.DiscountBasisPoints is { } requestedDiscount &&
            (requestedDiscount < 0 || requestedDiscount > Pricing.FullDiscountBasisPoints))
        {
            return ValidationProblem("El descuento debe estar entre 0 y 100 %.");
        }

        try
        {
            if (request.QuantityMilli is { } quantity)
            {
                await carts.SetQuantityAsync(options.TerminalId, lineId, quantity, cancellationToken);
            }

            if (request.DiscountBasisPoints is { } discount)
            {
                await carts.SetLineDiscountAsync(options.TerminalId, lineId, discount, cancellationToken);
            }

            return Ok(ToView(await carts.GetAsync(options.TerminalId, cancellationToken)));
        }
        catch (CartLineNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "linea_inexistente", detail: ex.Message);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return ValidationProblem(ex.Message);
        }
    }

    /// <summary>Descuento general: reemplaza el de cada línea para que no se sumen dos descuentos.</summary>
    [HttpPatch("cart/discount")]
    public async Task<IActionResult> CartDiscountAsync(
        [FromBody] CartDiscountRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var cart = await carts
                .SetCartDiscountAsync(options.TerminalId, request.DiscountBasisPoints, cancellationToken)
                .ConfigureAwait(false);

            return Ok(ToView(cart));
        }
        catch (EmptyCartException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "carrito_vacio", detail: ex.Message);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return ValidationProblem(ex.Message);
        }
    }

    // ------------------------------------------------------------- ventas en espera

    /// <summary>Ventas apartadas de esta caja, la más reciente primero.</summary>
    [HttpGet("cart/held")]
    public async Task<IActionResult> HeldCartsAsync(CancellationToken cancellationToken)
        => Ok(await carts.HeldAsync(options.TerminalId, cancellationToken));

    /// <summary>Aparta la venta actual con un nombre opcional y deja el mostrador libre.</summary>
    [HttpPost("cart/hold")]
    public async Task<IActionResult> HoldCartAsync(
        [FromBody] HoldRequest? request,
        CancellationToken cancellationToken)
    {
        try
        {
            var held = await carts.HoldAsync(options.TerminalId, request?.CustomerName, cancellationToken);
            var cart = await carts.GetAsync(options.TerminalId, cancellationToken);

            return Ok(new HoldResultView(ToView(cart), held));
        }
        catch (EmptyCartException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "carrito_vacio", detail: ex.Message);
        }
        catch (TooManyHeldException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "demasiadas_en_espera", detail: ex.Message);
        }
    }

    /// <summary>Devuelve una venta apartada al carrito activo.</summary>
    [HttpPost("cart/held/{cartId:guid}/resume")]
    public async Task<IActionResult> ResumeHeldAsync(Guid cartId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(ToView(await carts.ResumeAsync(options.TerminalId, cartId, cancellationToken)));
        }
        catch (CartBusyException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "carrito_en_curso", detail: ex.Message);
        }
        catch (HeldCartNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "venta_en_espera_inexistente", detail: ex.Message);
        }
    }

    /// <summary>Descarta una venta apartada (queda registrada como abandonada).</summary>
    [HttpDelete("cart/held/{cartId:guid}")]
    public async Task<IActionResult> DiscardHeldAsync(Guid cartId, CancellationToken cancellationToken)
    {
        try
        {
            await carts.DiscardHeldAsync(options.TerminalId, cartId, cancellationToken);
            return NoContent();
        }
        catch (HeldCartNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "venta_en_espera_inexistente", detail: ex.Message);
        }
    }

    /// <summary>Cobra el carrito con sus pagos, en una sola transacción.</summary>
    [HttpPost("cart/checkout")]
    public async Task<IActionResult> CheckoutAsync(
        [FromBody] CheckoutRequest? request,
        CancellationToken cancellationToken)
    {
        var payments = request?.Payments?
            .Select(x => new PaymentRequest(x.MethodId, x.AmountMinor, x.Reference))
            .ToList() ?? [];

        try
        {
            var sale = await carts
                .CheckoutAsync(options.TerminalId, HttpContext.Cashier(), payments, cancellationToken)
                .ConfigureAwait(false);

            return Created(
                $"/local/sales/{sale.Id}",
                new
                {
                    saleId = sale.Id,
                    totalMinor = sale.TotalMinor,
                    currency = sale.TotalCurrency.ToString(),
                    createdAt = sale.CreatedAt,
                });
        }
        catch (EmptyCartException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "carrito_vacio", detail: ex.Message);
        }
        catch (PaymentRequiredException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "pagos_requeridos", detail: ex.Message);
        }
        catch (PaymentMethodNotFoundException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "medio_de_pago_no_encontrado",
                detail: ex.Message,
                extensions: new Dictionary<string, object?> { ["methodId"] = ex.MethodId });
        }
        catch (InsufficientPaymentException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "pago_insuficiente",
                detail: ex.Message,
                extensions: new Dictionary<string, object?>
                {
                    ["requiredMinor"] = ex.RequiredMinor,
                    ["paidMinor"] = ex.PaidMinor,
                });
        }
        catch (ChangeRequiresCashException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "vuelto_requiere_efectivo", detail: ex.Message);
        }
        catch (CartCurrencyMismatchException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "moneda_distinta", detail: ex.Message);
        }
    }

    // -------------------------------------------------------------------- ventas

    /// <summary>
    /// Registra una venta directa, sin carrito. Si no se indican pagos se usa el efectivo.
    /// </summary>
    /// <remarks>Pensado para pruebas y atajos; la caja real usa el carrito.</remarks>
    [HttpPost("sales")]
    public async Task<IActionResult> RecordSaleAsync(
        [FromBody] RecordSaleRequest request,
        CancellationToken cancellationToken)
    {
        if (request.TotalMinor < 0)
        {
            return ValidationProblem("El total no puede ser negativo.");
        }

        if (!Enum.TryParse<Currency>(request.Currency, ignoreCase: true, out var currency))
        {
            return ValidationProblem($"Moneda no soportada: '{request.Currency}'.");
        }

        var cash = await db.PaymentMethods
            .FirstOrDefaultAsync(x => x.Code == "cash_ves" && x.IsActive, cancellationToken);

        if (cash is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "sin_medio_de_pago_efectivo",
                detail: "No hay un medio de pago en efectivo configurado.");
        }

        var total = new Money(request.TotalMinor, currency);

        var shift = await db.CashSessions
            .Where(x => x.TerminalId == options.TerminalId && x.Status == CashSessionStatus.Open)
            .OrderByDescending(x => x.OpenedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (shift is null)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "sin_turno",
                detail: "Abre la caja antes de vender.");
        }

        var intents = new List<PaymentIntent>
        {
            new(cash.Id, cash.Code, cash.Name, total.Minor, 0, currency, null, cash.AffectsDrawer),
        };

        var sale = await recorder
            .RecordAsync(options.TerminalId, total, intents, HttpContext.Cashier(), shift.Id, cancellationToken)
            .ConfigureAwait(false);

        if (cash.AffectsDrawer && total.Minor > 0)
        {
            db.CashMovements.Add(new CashMovement
            {
                Id = Guid.CreateVersion7(),
                SessionId = shift.Id,
                Kind = CashMovementKind.Sale,
                AmountMinor = total.Minor,
                Currency = currency,
                Reference = sale.Id.ToString(),
                UserId = HttpContext.Cashier().Id,
                UserName = HttpContext.Cashier().Name,
                CreatedAt = sale.CreatedAt,
            });

            await db.SaveChangesAsync(cancellationToken);
        }

        return Created(
            $"/local/sales/{sale.Id}",
            new
            {
                saleId = sale.Id,
                totalMinor = sale.TotalMinor,
                currency = sale.TotalCurrency.ToString(),
                createdAt = sale.CreatedAt,
                status = sale.Status.ToString(),
            });
    }

    [HttpGet("sales")]
    public async Task<IActionResult> ListSalesAsync(
        [FromQuery] int limit = 50,
        [FromQuery] string? date = null,
        CancellationToken cancellationToken = default)
    {
        DateOnly? day = null;

        if (!string.IsNullOrWhiteSpace(date))
        {
            if (!DateOnly.TryParseExact(date, "yyyy-MM-dd", out var parsed))
            {
                return ValidationProblem("La fecha debe venir como yyyy-MM-dd.");
            }

            day = parsed;
        }

        return Ok(await sales.ListAsync(options.TerminalId, day, limit, cancellationToken));
    }

    /// <summary>Detalle de una venta: líneas, pagos y cuánto queda devolvible de cada una.</summary>
    [HttpGet("sales/{saleId:guid}")]
    public async Task<IActionResult> SaleDetailAsync(Guid saleId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await sales.GetAsync(options.TerminalId, saleId, cancellationToken));
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "venta_inexistente", detail: ex.Message);
        }
    }

    /// <summary>Quien cobra sale de la sesión, no de lo que envíe el cliente.</summary>
    private static CartView ToView(Cart? cart)
    {
        var lines = cart?.Lines
            .OrderBy(x => x.CreatedAt)
            .Select(x => new CartLineView(
                x.Id,
                x.Description,
                x.QuantityMilli,
                x.UnitPriceMinor,
                x.NetMinor,
                x.TaxMinor,
                x.TotalMinor,
                x.ProductVariantId,
                x.SaleUnit.ToString(),
                x.DiscountMinor,
                x.DiscountBasisPoints))
            .ToList() ?? [];

        return new CartView(
            cart?.Id,
            (cart?.Currency ?? Currency.VES).ToString(),
            cart?.CustomerName,
            lines,
            lines.Sum(x => x.NetMinor),
            lines.Sum(x => x.TaxMinor),
            lines.Sum(x => x.TotalMinor),
            lines.Count,
            lines.Sum(x => x.DiscountMinor));
    }
}

public sealed record RecordSaleRequest(long TotalMinor, string Currency, string? CashierName);

public sealed record HoldRequest(string? CustomerName);

public sealed record HoldResultView(CartView Cart, IReadOnlyList<HeldCartView> Held);

public sealed record AddLineRequest(
    Guid? VariantId,
    long? QuantityMilli,
    long? AmountMinor,
    string? Currency,
    string? Description);

public sealed record CheckoutRequest(IReadOnlyList<PaymentRequestDto>? Payments);

public sealed record PaymentRequestDto(Guid MethodId, long AmountMinor, string? Reference);

public sealed record UpdateLineRequest(long? QuantityMilli, int? DiscountBasisPoints);

public sealed record CartDiscountRequest(int DiscountBasisPoints);

public sealed record PaymentMethodView(
    Guid Id,
    string Code,
    string Name,
    string Currency,
    string Kind,
    bool AffectsDrawer,
    bool RequiresReference,
    string OfflinePolicy,
    bool UnavailableOffline);

public sealed record CartLineView(
    Guid LineId,
    string Description,
    long QuantityMilli,
    long UnitPriceMinor,
    long NetMinor,
    long TaxMinor,
    long TotalMinor,
    Guid? VariantId,
    string SalesUnit,
    long DiscountMinor = 0,
    int DiscountBasisPoints = 0);

public sealed record CartView(
    Guid? CartId,
    string Currency,
    string? CustomerName,
    IReadOnlyList<CartLineView> Lines,
    long NetMinor,
    long TaxMinor,
    long TotalMinor,
    int Count,
    long DiscountMinor = 0);
