using System.Data;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Domain.Pricing;
using Pos.Domain.Sales;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.Infrastructure.Sqlite.Sales;

public sealed class CartCurrencyMismatchException(Currency cartCurrency, Currency requested)
    : Exception($"El carrito está en {cartCurrency} y se intentó cobrar en {requested}.")
{
    public Currency CartCurrency { get; } = cartCurrency;

    public Currency Requested { get; } = requested;
}

public sealed class EmptyCartException()
    : Exception("El carrito está vacío.");

/// <summary>Ya hay una venta a medio hacer: no se puede traer otra sin cerrar o apartar la actual.</summary>
public sealed class CartBusyException()
    : Exception("Ya hay una venta en curso. Cóbrala o ponla en espera antes de retomar otra.");

public sealed class HeldCartNotFoundException(Guid cartId)
    : Exception("La venta en espera no existe o ya fue retomada.")
{
    public Guid CartId { get; } = cartId;
}

public sealed class CartLineNotFoundException(Guid lineId)
    : Exception("La línea no existe en el carrito.")
{
    public Guid LineId { get; } = lineId;
}

public sealed class TooManyHeldException(int max)
    : Exception($"Ya hay {max} ventas en espera. Retoma o descarta alguna antes de apartar otra.")
{
    public int Max { get; } = max;
}

/// <summary>Resumen de una venta apartada, para la lista del cajero.</summary>
public sealed record HeldCartView(
    Guid CartId,
    string? CustomerName,
    int Count,
    long TotalMinor,
    string Currency,
    DateTimeOffset HeldAt);

public sealed class VariantNotFoundException(Guid variantId)
    : Exception($"La variante {variantId} no existe o está inactiva.")
{
    public Guid VariantId { get; } = variantId;
}

/// <summary>
/// Carrito activo de la terminal. El total y el impuesto los calcula siempre el agente.
/// </summary>
public sealed class CartService(
    LocalDbContext db,
    SaleRecorder recorder,
    SettingsService settings,
    TimeProvider clock)
{
    public async Task<Cart?> GetAsync(string terminalId, CancellationToken cancellationToken = default)
        => await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

    public async Task<Cart> GetOrCreateAsync(
        string terminalId,
        Currency currency,
        CancellationToken cancellationToken = default)
    {
        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

        if (cart is not null)
        {
            return cart;
        }

        var now = clock.GetUtcNow();

        cart = new Cart
        {
            Id = Guid.CreateVersion7(),
            TerminalId = terminalId,
            Currency = currency,
            Status = CartStatus.Open,
            CreatedAt = now,
            UpdatedAt = now,
        };

        db.Carts.Add(cart);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    /// <summary>
    /// Agrega una presentación del catálogo. Si ya está en el carrito al mismo precio, suma
    /// cantidad en lugar de crear una línea repetida.
    /// </summary>
    /// <summary>Más de un millón de unidades en una línea no es una venta: es un error de tecleo.</summary>
    public const long MaxQuantityMilli = 1_000_000_000;

    public async Task<Cart> AddVariantAsync(
        string terminalId,
        Guid variantId,
        long quantityMilli,
        CancellationToken cancellationToken = default)
    {
        if (quantityMilli <= 0 || quantityMilli > MaxQuantityMilli)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityMilli), "La cantidad no es válida.");
        }

        var row = await (
                from variant in db.ProductVariants
                join product in db.Products on variant.ProductId equals product.Id
                join tax in db.TaxRates on product.TaxRateId equals tax.Id
                where variant.Id == variantId && variant.IsActive && product.IsActive
                select new { Variant = variant, Product = product, Tax = tax })
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? throw new VariantNotFoundException(variantId);

        var cart = await GetOrCreateAsync(terminalId, row.Variant.Currency, cancellationToken)
            .ConfigureAwait(false);

        if (cart.Currency != row.Variant.Currency)
        {
            throw new CartCurrencyMismatchException(cart.Currency, row.Variant.Currency);
        }

        var now = clock.GetUtcNow();

        var quotes = await settings.GetRateQuotesAsync(cancellationToken).ConfigureAwait(false);
        var config = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);
        var resolved = PriceResolver.ResolveDetailed(row.Variant, quotes, config.RoundingMinor);
        var unitPriceMinor = resolved.Minor;

        var existing = cart.Lines.FirstOrDefault(line =>
            line.ProductVariantId == variantId && line.UnitPriceMinor == unitPriceMinor);

        if (existing is not null)
        {
            existing.QuantityMilli += quantityMilli;
            Recalculate(cart, existing);
        }
        else
        {
            var line = new CartLine
            {
                Id = Guid.CreateVersion7(),
                CartId = cart.Id,
                ProductVariantId = variantId,
                Description = row.Variant.Name is null
                    ? row.Product.Name
                    : $"{row.Product.Name} · {row.Variant.Name}",
                QuantityMilli = quantityMilli,
                UnitPriceMinor = unitPriceMinor,
                SaleUnit = row.Variant.SaleUnit,
                TaxRateBp = (int)decimal.Round(row.Tax.Rate * 10_000m, 0, MidpointRounding.AwayFromZero),
                PricesIncludeTax = config.PricesIncludeTax,
                RateSource = resolved.Source?.ToString(),
                RateMicros = resolved.Rate is { } rate
                    ? (long)decimal.Round(rate * 1_000_000m, 0, MidpointRounding.AwayFromZero)
                    : null,
                RateVersion = resolved.Version,
                CreatedAt = now,
            };

            Recalculate(cart, line);
            db.CartLines.Add(line);
        }

        cart.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    /// <summary>Línea de importe libre, sin producto ni impuesto (cobros varios, propinas).</summary>
    public async Task<Cart> AddFreeAmountAsync(
        string terminalId,
        Currency currency,
        long amountMinor,
        string description,
        CancellationToken cancellationToken = default)
    {
        if (amountMinor <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(amountMinor), "El importe debe ser positivo.");
        }

        var cart = await GetOrCreateAsync(terminalId, currency, cancellationToken).ConfigureAwait(false);

        if (cart.Currency != currency)
        {
            throw new CartCurrencyMismatchException(cart.Currency, currency);
        }

        var now = clock.GetUtcNow();

        var line = new CartLine
        {
            Id = Guid.CreateVersion7(),
            CartId = cart.Id,
            ProductVariantId = null,
            Description = string.IsNullOrWhiteSpace(description) ? "Importe libre" : description.Trim(),
            QuantityMilli = Quantity.Scale,
            UnitPriceMinor = amountMinor,
            TaxRateBp = 0,
            PricesIncludeTax = false,
            CreatedAt = now,
        };

        Recalculate(cart, line);
        db.CartLines.Add(line);

        cart.UpdatedAt = now;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    public async Task<Cart?> RemoveLineAsync(
        string terminalId,
        Guid lineId,
        CancellationToken cancellationToken = default)
    {
        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

        if (cart is null)
        {
            return null;
        }

        var line = cart.Lines.FirstOrDefault(x => x.Id == lineId);
        if (line is not null)
        {
            cart.Lines.Remove(line);
            db.CartLines.Remove(line);
            cart.UpdatedAt = clock.GetUtcNow();

            await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return cart;
    }

    /// <summary>
    /// Cambia la cantidad de una línea. La usa el botón +/− del carrito y la corrección del peso
    /// de un producto por kilo. La cantidad se guarda en milésimas.
    /// </summary>
    public async Task<Cart> SetQuantityAsync(
        string terminalId,
        Guid lineId,
        long quantityMilli,
        CancellationToken cancellationToken = default)
    {
        if (quantityMilli <= 0 || quantityMilli > MaxQuantityMilli)
        {
            throw new ArgumentOutOfRangeException(nameof(quantityMilli), "La cantidad no es válida.");
        }

        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false)
                   ?? throw new CartLineNotFoundException(lineId);

        var line = cart.Lines.FirstOrDefault(x => x.Id == lineId)
                   ?? throw new CartLineNotFoundException(lineId);

        line.QuantityMilli = quantityMilli;
        Recalculate(cart, line);

        cart.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    /// <summary>Descuento de una línea en puntos base: 1000 = 10 %.</summary>
    public async Task<Cart> SetLineDiscountAsync(
        string terminalId,
        Guid lineId,
        int discountBasisPoints,
        CancellationToken cancellationToken = default)
    {
        ValidarDescuento(discountBasisPoints);

        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false)
                   ?? throw new CartLineNotFoundException(lineId);

        var line = cart.Lines.FirstOrDefault(x => x.Id == lineId)
                   ?? throw new CartLineNotFoundException(lineId);

        line.DiscountBasisPoints = discountBasisPoints;
        Recalculate(cart, line);

        cart.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    /// <summary>
    /// Descuento general: se aplica a todas las líneas del carrito. Reemplaza el descuento que
    /// tuviera cada una, para que el cajero no tenga que pensar en dos descuentos a la vez.
    /// </summary>
    public async Task<Cart> SetCartDiscountAsync(
        string terminalId,
        int discountBasisPoints,
        CancellationToken cancellationToken = default)
    {
        ValidarDescuento(discountBasisPoints);

        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false)
                   ?? throw new EmptyCartException();

        foreach (var line in cart.Lines)
        {
            line.DiscountBasisPoints = discountBasisPoints;
            Recalculate(cart, line);
        }

        cart.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    public async Task ClearAsync(string terminalId, CancellationToken cancellationToken = default)
    {
        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

        if (cart is null)
        {
            return;
        }

        db.CartLines.RemoveRange(cart.Lines);
        cart.Lines.Clear();
        cart.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    // ------------------------------------------------------------ ventas en espera

    /// <summary>Más de esto deja de ser una excepción y pasa a ser desorden en el mostrador.</summary>
    public const int MaxHeld = 20;

    public async Task<IReadOnlyList<HeldCartView>> HeldAsync(
        string terminalId,
        CancellationToken cancellationToken = default)
    {
        var carts = await db.Carts
            .AsNoTracking()
            .Include(x => x.Lines)
            .Where(x => x.TerminalId == terminalId && x.Status == CartStatus.Held)
            .OrderByDescending(x => x.HeldAt)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return carts
            .Select(x => new HeldCartView(
                x.Id,
                x.CustomerName,
                x.Lines.Count,
                x.Lines.Sum(line => line.TotalMinor),
                x.Currency.ToString(),
                x.HeldAt ?? x.UpdatedAt))
            .ToList();
    }

    /// <summary>
    /// Aparta la venta actual para atender a otra persona. El carrito deja de estar activo, pero
    /// conserva sus líneas y sus precios: al retomarla se cobra exactamente lo que se mostró.
    /// </summary>
    public async Task<IReadOnlyList<HeldCartView>> HoldAsync(
        string terminalId,
        string? customerName,
        CancellationToken cancellationToken = default)
    {
        var cart = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

        if (cart is null || cart.Lines.Count == 0)
        {
            throw new EmptyCartException();
        }

        var held = await db.Carts
            .CountAsync(x => x.TerminalId == terminalId && x.Status == CartStatus.Held, cancellationToken)
            .ConfigureAwait(false);

        if (held >= MaxHeld)
        {
            throw new TooManyHeldException(MaxHeld);
        }

        var now = clock.GetUtcNow();

        cart.Status = CartStatus.Held;
        cart.CustomerName = NormalizarNombre(customerName);
        cart.HeldAt = now;
        cart.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return await HeldAsync(terminalId, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Devuelve una venta apartada al mostrador.</summary>
    public async Task<Cart> ResumeAsync(
        string terminalId,
        Guid cartId,
        CancellationToken cancellationToken = default)
    {
        var current = await FindOpenAsync(terminalId, cancellationToken).ConfigureAwait(false);

        if (current is { Lines.Count: > 0 })
        {
            throw new CartBusyException();
        }

        var cart = await db.Carts
            .Include(x => x.Lines)
            .FirstOrDefaultAsync(
                x => x.Id == cartId && x.TerminalId == terminalId && x.Status == CartStatus.Held,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new HeldCartNotFoundException(cartId);

        var now = clock.GetUtcNow();

        // Solo puede haber un carrito abierto: el vacío que quedó se descarta.
        if (current is not null)
        {
            current.Status = CartStatus.Abandoned;
            current.UpdatedAt = now;
        }

        cart.Status = CartStatus.Open;
        cart.HeldAt = null;
        cart.UpdatedAt = now;

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return cart;
    }

    /// <summary>
    /// Descarta una venta en espera. No se borra: queda como abandonada para poder auditar qué se
    /// dejó de cobrar y cuándo.
    /// </summary>
    public async Task DiscardHeldAsync(
        string terminalId,
        Guid cartId,
        CancellationToken cancellationToken = default)
    {
        var cart = await db.Carts
            .FirstOrDefaultAsync(
                x => x.Id == cartId && x.TerminalId == terminalId && x.Status == CartStatus.Held,
                cancellationToken)
            .ConfigureAwait(false)
            ?? throw new HeldCartNotFoundException(cartId);

        cart.Status = CartStatus.Abandoned;
        cart.HeldAt = null;
        cart.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static string? NormalizarNombre(string? customerName)
    {
        var name = customerName?.Trim();

        if (string.IsNullOrEmpty(name))
        {
            return null;
        }

        return name.Length <= 80 ? name : name[..80];
    }

    /// <summary>
    /// Cobra el carrito con sus pagos: venta, pagos, evento de Outbox y cierre del carrito,
    /// todo atómico.
    /// </summary>
    public async Task<Sale> CheckoutAsync(
        string terminalId,
        CashierRef cashier,
        IReadOnlyList<PaymentRequest> payments,
        CancellationToken cancellationToken = default)
    {
        await using var transaction =
            await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var cart = await db.Carts
            .Include(x => x.Lines)
            .Where(x => x.TerminalId == terminalId && x.Status == CartStatus.Open)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        if (cart is null || cart.Lines.Count == 0)
        {
            throw new EmptyCartException();
        }

        var total = new Money(cart.Lines.Sum(x => x.TotalMinor), cart.Currency);

        // Sin turno abierto no hay venta: el efectivo tiene que caer en alguna gaveta.
        var session = await db.CashSessions
            .Include(x => x.Movements)
            .Where(x => x.TerminalId == terminalId && x.Status == CashSessionStatus.Open)
            .OrderByDescending(x => x.OpenedAt)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false)
            ?? throw new NoOpenShiftException();

        var intents = await ValidarPagosAsync(cart, total, payments, cancellationToken).ConfigureAwait(false);

        var lines = cart.Lines
            .OrderBy(x => x.CreatedAt)
            .Select(x => new SaleLineInput(
                x.ProductVariantId,
                x.Description,
                x.QuantityMilli,
                x.UnitPriceMinor,
                x.DiscountBasisPoints,
                x.DiscountMinor,
                x.SaleUnit,
                x.TaxRateBp,
                x.PricesIncludeTax,
                x.NetMinor,
                x.TaxMinor,
                x.TotalMinor,
                x.RateSource,
                x.RateMicros,
                x.RateVersion))
            .ToList();

        var sale = await recorder
            .RecordWithinTransactionAsync(
                terminalId,
                total,
                intents,
                cashier,
                session.Id,
                lines,
                cancellationToken: cancellationToken)
            .ConfigureAwait(false);

        RegistrarEfectivo(session, sale, intents, cashier, cart.Currency);

        cart.Status = CartStatus.Completed;
        cart.CompletedSaleId = sale.Id;
        cart.UpdatedAt = clock.GetUtcNow();

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        return sale;
    }

    /// <summary>
    /// Valida los pagos y reparte el vuelto al primer medio en efectivo.
    /// </summary>
    private async Task<IReadOnlyList<PaymentIntent>> ValidarPagosAsync(
        Cart cart,
        Money total,
        IReadOnlyList<PaymentRequest> payments,
        CancellationToken cancellationToken)
    {
        // Un carrito con 100 % de descuento se cobra sin pagos: no hay dinero que mover.
        if (total.Minor == 0)
        {
            return [];
        }

        if (payments.Count == 0)
        {
            throw new PaymentRequiredException();
        }

        var methodIds = payments.Select(x => x.MethodId).Distinct().ToList();

        var methods = await db.PaymentMethods
            .Where(x => methodIds.Contains(x.Id) && x.IsActive)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        if (methods.Count != methodIds.Count)
        {
            var missing = methodIds.First(id => methods.All(x => x.Id != id));
            throw new PaymentMethodNotFoundException(missing);
        }

        foreach (var payment in payments)
        {
            if (payment.AmountMinor <= 0)
            {
                throw new ArgumentOutOfRangeException(nameof(payments), "Cada pago debe ser positivo.");
            }

            var method = methods.First(x => x.Id == payment.MethodId);
            if (method.Currency != cart.Currency)
            {
                throw new CartCurrencyMismatchException(cart.Currency, method.Currency);
            }
        }

        var paid = payments.Sum(x => x.AmountMinor);

        if (paid < total.Minor)
        {
            throw new InsufficientPaymentException(total.Minor, paid);
        }

        var change = paid - total.Minor;

        var cashIndex = payments
            .Select((payment, index) => new { payment, index })
            .Where(x => methods.First(m => m.Id == x.payment.MethodId).AffectsDrawer)
            .Select(x => (int?)x.index)
            .FirstOrDefault();

        if (change > 0 && cashIndex is null)
        {
            throw new ChangeRequiresCashException();
        }

        return payments
            .Select((payment, index) =>
            {
                var method = methods.First(x => x.Id == payment.MethodId);

                return new PaymentIntent(
                    method.Id,
                    method.Code,
                    method.Name,
                    payment.AmountMinor,
                    index == cashIndex ? change : 0,
                    cart.Currency,
                    payment.Reference,
                    method.AffectsDrawer);
            })
            .ToList();
    }

    /// <summary>
    /// Anota en el turno el efectivo que entra a la gaveta, ya descontado el vuelto.
    /// </summary>
    private void RegistrarEfectivo(
        CashSession session,
        Sale sale,
        IReadOnlyList<PaymentIntent> intents,
        CashierRef cashier,
        Currency currency)
    {
        var now = clock.GetUtcNow();

        foreach (var intent in intents.Where(x => x.AffectsDrawer))
        {
            var neto = intent.AmountMinor - intent.ChangeMinor;

            if (neto <= 0)
            {
                continue;
            }

            db.CashMovements.Add(new CashMovement
            {
                Id = Guid.CreateVersion7(),
                SessionId = session.Id,
                Kind = CashMovementKind.Sale,
                AmountMinor = neto,
                Currency = currency,
                Reference = sale.Id.ToString(),
                UserId = cashier.Id,
                UserName = cashier.Name,
                CreatedAt = now,
            });
        }
    }

    private Task<Cart?> FindOpenAsync(string terminalId, CancellationToken cancellationToken) =>
        db.Carts
            .Include(x => x.Lines)
            .Where(x => x.TerminalId == terminalId && x.Status == CartStatus.Open)
            .OrderByDescending(x => x.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);

    private static void ValidarDescuento(int discountBasisPoints)
    {
        if (discountBasisPoints is < 0 or > Domain.Sales.Pricing.FullDiscountBasisPoints)
        {
            throw new ArgumentOutOfRangeException(
                nameof(discountBasisPoints),
                "El descuento debe estar entre 0 y 100 %.");
        }
    }

    private static void Recalculate(Cart cart, CartLine line)
    {
        var pricing = Pricing.Compute(
            new Money(line.UnitPriceMinor, cart.Currency),
            new Quantity(line.QuantityMilli),
            line.TaxRateBp / 10_000m,
            line.PricesIncludeTax,
            line.DiscountBasisPoints);

        line.DiscountMinor = pricing.DiscountMinor;
        line.NetMinor = pricing.NetMinor;
        line.TaxMinor = pricing.TaxMinor;
        line.TotalMinor = pricing.TotalMinor;
    }
}
