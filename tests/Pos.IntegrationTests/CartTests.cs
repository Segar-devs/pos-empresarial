using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Cash;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.Infrastructure.Sqlite.Cash;
using Pos.Infrastructure.Sqlite.Payments;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Persistence.Entities;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.IntegrationTests;

/// <summary>
/// El total y el impuesto del carrito los calcula el agente, nunca el cliente.
/// </summary>
public sealed class CartTests : IDisposable
{
    private const string Terminal = "T-CART";
    private static readonly CashierRef Caja = new(null, "Prueba");

    private readonly SqliteConnection _connection;
    private readonly LocalDbContext _db;

    public CartTests()
    {
        _connection = new SqliteConnection("DataSource=:memory:");
        _connection.Open();

        var options = new DbContextOptionsBuilder<LocalDbContext>()
            .UseSqlite(_connection)
            .Options;

        _db = new LocalDbContext(options);
        _db.Database.EnsureCreated();
        PaymentMethodSeeder.SeedIfEmptyAsync(_db).GetAwaiter().GetResult();

        new CashService(_db, TimeProvider.System)
            .OpenAsync(Terminal, new CashierRef(null, "Prueba"), 0)
            .GetAwaiter()
            .GetResult();
    }

    [Fact]
    public async Task El_importe_libre_se_suma_al_total_sin_impuesto()
    {
        var carts = CrearServicio();

        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 12500, "Importe libre", CancellationToken.None);
        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 4000, "Importe libre", CancellationToken.None);

        Assert.Equal(2, cart.Lines.Count);
        Assert.Equal(16500, cart.Lines.Sum(x => x.TotalMinor));
        Assert.Equal(0, cart.Lines.Sum(x => x.TaxMinor));
    }

    [Fact]
    public async Task Cambiar_de_moneda_a_mitad_del_carrito_se_rechaza()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 5000, "Importe libre", CancellationToken.None);

        var ex = await Assert.ThrowsAsync<CartCurrencyMismatchException>(() =>
            carts.AddFreeAmountAsync(Terminal, Currency.USD, 1000, "Importe libre", CancellationToken.None));

        Assert.Equal(Currency.VES, ex.CartCurrency);
        Assert.Equal(Currency.USD, ex.Requested);
    }

    [Fact]
    public async Task El_impuesto_se_calcula_y_se_congela_en_la_linea()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var cafe = await _db.ProductVariants.SingleAsync(x => x.Sku == "CAF-250");
        var carts = CrearServicio();

        var cart = await carts.AddVariantAsync(Terminal, cafe.Id, Quantity.Scale, CancellationToken.None);
        var line = cart.Lines.Single();

        // Bs 78,50 con IVA 16 % incluido → base 67,67 + 10,83
        Assert.Equal(7850, line.TotalMinor);
        Assert.Equal(6767, line.NetMinor);
        Assert.Equal(1083, line.TaxMinor);
        Assert.Equal(1600, line.TaxRateBp);
    }

    [Fact]
    public async Task Un_producto_exento_no_genera_impuesto()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var pan = await _db.ProductVariants.SingleAsync(x => x.Sku == "PAN-CAM");
        var carts = CrearServicio();

        var cart = await carts.AddVariantAsync(Terminal, pan.Id, Quantity.Scale, CancellationToken.None);
        var line = cart.Lines.Single();

        Assert.Equal(3500, line.NetMinor);
        Assert.Equal(0, line.TaxMinor);
        Assert.Equal(3500, line.TotalMinor);
    }

    [Fact]
    public async Task La_linea_congela_la_tasa_aplicada_y_su_version()
    {
        var settings = new SettingsService(_db, TimeProvider.System);

        await settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);
        await settings.SetRateAsync(RateSource.BcvUsd, 40m, CancellationToken.None);

        var variantId = await CrearProductoEnDolaresAsync("DOL-CART", referenceUsd: 1000);

        var carts = CrearServicio();
        var cart = await carts.AddVariantAsync(Terminal, variantId, Quantity.Scale, CancellationToken.None);
        var line = cart.Lines.Single();

        // 10,00 USD × 40,00 = 400,00 Bs, con la versión 2 de la tasa.
        Assert.Equal(40000, line.UnitPriceMinor);
        Assert.Equal("BcvUsd", line.RateSource);
        Assert.Equal(40_000_000, line.RateMicros);
        Assert.Equal(2, line.RateVersion);
    }

    [Fact]
    public async Task El_ticket_muestra_la_tasa_con_la_que_se_cobro()
    {
        var settings = new SettingsService(_db, TimeProvider.System);
        await settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);

        var variantId = await CrearProductoEnDolaresAsync("DOL-TICKET", referenceUsd: 1000);

        var carts = CrearServicio();
        await carts.AddVariantAsync(Terminal, variantId, Quantity.Scale, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(36500)], CancellationToken.None);

        var ticket = await new TicketService(_db, settings).BuildAsync(sale.Id, CancellationToken.None);
        var rate = Assert.Single(ticket.Rates!);

        Assert.Equal("BcvUsd", rate.Source);
        Assert.Equal(36.5m, rate.Rate);
        Assert.Equal(1, rate.Version);

        // 10,00 USD al mismo valor: la referencia coincide con el precio de lista.
        Assert.Equal(1000, ticket.ReferenceUsdMinor);
    }

    [Fact]
    public async Task El_ticket_lleva_la_referencia_en_dolares_si_el_negocio_la_pide()
    {
        var settings = new SettingsService(_db, TimeProvider.System);
        await settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);

        await CatalogSeeder.SeedIfEmptyAsync(_db);
        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");

        var carts = CrearServicio();
        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(1200)], CancellationToken.None);
        var ticket = await new TicketService(_db, settings).BuildAsync(sale.Id, CancellationToken.None);

        // 12,00 Bs ÷ 36,50 = 0,33 USD
        Assert.Equal(33, ticket.ReferenceUsdMinor);
        Assert.Equal(36.5m, ticket.UsdRate);
    }

    [Fact]
    public async Task El_ticket_lleva_la_referencia_aunque_la_pantalla_este_en_bolivares()
    {
        var settings = new SettingsService(_db, TimeProvider.System);
        await settings.SetRateAsync(RateSource.BcvUsd, 36.5m, CancellationToken.None);

        var business = await settings.GetEntityAsync(CancellationToken.None);
        business.DisplayCurrency = DisplayCurrency.Ves;
        await _db.SaveChangesAsync(CancellationToken.None);

        await CatalogSeeder.SeedIfEmptyAsync(_db);
        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");

        var carts = CrearServicio();
        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(1200)], CancellationToken.None);
        var ticket = await new TicketService(_db, settings).BuildAsync(sale.Id, CancellationToken.None);

        // La pantalla puede estar solo en bolívares; el ticket es el documento y lleva ambos.
        Assert.Equal(33, ticket.ReferenceUsdMinor);
        Assert.Equal(36.5m, ticket.UsdRate);
    }

    /// <summary>Crea una presentación referenciada en dólares y devuelve su id.</summary>
    private async Task<Guid> CrearProductoEnDolaresAsync(string sku, long referenceUsd)
    {
        await TaxRateSeeder.SeedIfEmptyAsync(_db, CancellationToken.None);

        var iva = await _db.TaxRates.FirstAsync();

        var admin = new CatalogAdminService(_db, new SettingsService(_db, TimeProvider.System));

        var productId = await admin.CreateAsync(
            new ProductInput(
                $"Producto {sku}",
                null,
                iva.Id,
                false,
                [
                    new VariantInput(
                        null,
                        null,
                        sku,
                        null,
                        0,
                        Currency.VES,
                        PriceMode.FromUsd,
                        referenceUsd),
                ]),
            CancellationToken.None);

        return await _db.ProductVariants
            .Where(x => x.ProductId == productId)
            .Select(x => x.Id)
            .SingleAsync();
    }

    [Fact]
    public async Task Agregar_el_mismo_producto_dos_veces_suma_cantidad_en_vez_de_duplicar_la_linea()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");
        var carts = CrearServicio();

        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);
        var cart = await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);

        var line = Assert.Single(cart.Lines);
        Assert.Equal(2000, line.QuantityMilli);
        Assert.Equal(2400, line.TotalMinor);
    }

    [Fact]
    public async Task Apartar_la_venta_la_saca_del_mostrador_y_la_deja_en_la_lista()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");
        var carts = CrearServicio();

        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);

        var held = await carts.HoldAsync(Terminal, "Juan Pérez", CancellationToken.None);

        var item = Assert.Single(held);
        Assert.Equal("Juan Pérez", item.CustomerName);
        Assert.Equal(1, item.Count);
        Assert.Equal(1200, item.TotalMinor);

        // El mostrador queda libre: no hay carrito activo.
        Assert.Null(await carts.GetAsync(Terminal, CancellationToken.None));
    }

    [Fact]
    public async Task Retomar_devuelve_las_lineas_y_el_nombre_del_cliente()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var cafe = await _db.ProductVariants.SingleAsync(x => x.Sku == "CAF-250");
        var carts = CrearServicio();

        await carts.AddVariantAsync(Terminal, cafe.Id, Quantity.Scale, CancellationToken.None);
        var held = await carts.HoldAsync(Terminal, "María", CancellationToken.None);

        var cart = await carts.ResumeAsync(Terminal, held[0].CartId, CancellationToken.None);

        Assert.Equal(CartStatus.Open, cart.Status);
        Assert.Equal("María", cart.CustomerName);
        Assert.Equal(7850, cart.Lines.Single().TotalMinor);
        Assert.Empty(await carts.HeldAsync(Terminal, CancellationToken.None));
    }

    [Fact]
    public async Task No_se_puede_retomar_si_ya_hay_otra_venta_en_curso()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");
        var carts = CrearServicio();

        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);
        var held = await carts.HoldAsync(Terminal, "Juan", CancellationToken.None);

        // Empieza otra venta y no la cierra.
        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);

        await Assert.ThrowsAsync<CartBusyException>(() =>
            carts.ResumeAsync(Terminal, held[0].CartId, CancellationToken.None));
    }

    [Fact]
    public async Task Descartar_una_venta_en_espera_la_quita_de_la_lista_sin_borrarla()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");
        var carts = CrearServicio();

        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);
        var held = await carts.HoldAsync(Terminal, null, CancellationToken.None);

        await carts.DiscardHeldAsync(Terminal, held[0].CartId, CancellationToken.None);

        Assert.Empty(await carts.HeldAsync(Terminal, CancellationToken.None));

        var cart = await _db.Carts.SingleAsync(x => x.Id == held[0].CartId);
        Assert.Equal(CartStatus.Abandoned, cart.Status);
    }

    [Fact]
    public async Task Un_carrito_vacio_no_se_puede_apartar()
    {
        var carts = CrearServicio();

        await Assert.ThrowsAsync<EmptyCartException>(() =>
            carts.HoldAsync(Terminal, "Nadie", CancellationToken.None));
    }

    [Fact]
    public async Task El_tope_de_ventas_en_espera_se_respeta()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        // Se llena la lista sin pasar por el servicio para no apartar veinte veces.
        for (var i = 0; i < CartService.MaxHeld; i++)
        {
            _db.Carts.Add(new Cart
            {
                Id = Guid.CreateVersion7(),
                TerminalId = Terminal,
                Currency = Currency.VES,
                Status = CartStatus.Held,
                CustomerName = $"Cliente {i}",
                HeldAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow,
                UpdatedAt = DateTimeOffset.UtcNow,
            });
        }

        await _db.SaveChangesAsync(CancellationToken.None);

        var agua = await _db.ProductVariants.SingleAsync(x => x.Sku == "AGU-600");
        var carts = CrearServicio();
        await carts.AddVariantAsync(Terminal, agua.Id, Quantity.Scale, CancellationToken.None);

        await Assert.ThrowsAsync<TooManyHeldException>(() =>
            carts.HoldAsync(Terminal, "Otro", CancellationToken.None));
    }

    [Fact]
    public async Task Una_venta_retomada_se_cobra_con_sus_precios()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var cafe = await _db.ProductVariants.SingleAsync(x => x.Sku == "CAF-250");
        var carts = CrearServicio();

        await carts.AddVariantAsync(Terminal, cafe.Id, Quantity.Scale, CancellationToken.None);
        var held = await carts.HoldAsync(Terminal, "María", CancellationToken.None);
        await carts.ResumeAsync(Terminal, held[0].CartId, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(7850)], CancellationToken.None);

        Assert.Equal(7850, sale.TotalMinor);
        Assert.Equal(1, await _db.Sales.CountAsync());
    }

    [Fact]
    public async Task Vender_por_kilo_calcula_el_precio_del_peso()
    {
        await TaxRateSeeder.SeedIfEmptyAsync(_db);

        var iva = await _db.TaxRates.FirstAsync();
        var settings = new SettingsService(_db, TimeProvider.System);
        var admin = new CatalogAdminService(_db, settings);

        await admin.CreateAsync(
            new ProductInput(
                "Pollo entero",
                null,
                iva.Id,
                false,
                [
                    new VariantInput(
                        null,
                        null,
                        "POLLO-KG",
                        null,
                        1000,
                        Currency.VES,
                        PriceMode.FixedVes,
                        0,
                        SaleUnit.Kilogram),
                ]),
            CancellationToken.None);

        var pollo = await _db.ProductVariants.SingleAsync(x => x.Sku == "POLLO-KG");
        var carts = CrearServicio();

        // 2,5 kg + 5 kg = 7,5 kg a Bs 10,00 por kilo → Bs 75,00
        await carts.AddVariantAsync(Terminal, pollo.Id, 2500, CancellationToken.None);
        var cart = await carts.AddVariantAsync(Terminal, pollo.Id, 5000, CancellationToken.None);

        var line = Assert.Single(cart.Lines);

        Assert.Equal(7500, line.QuantityMilli);
        Assert.Equal(7500, line.TotalMinor);
        Assert.Equal(SaleUnit.Kilogram, line.SaleUnit);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(7500)], CancellationToken.None);
        var ticket = await new TicketService(_db, settings).BuildAsync(sale.Id, CancellationToken.None);
        var ticketLine = Assert.Single(ticket.Lines);

        Assert.Equal(SaleUnit.Kilogram, ticketLine.SaleUnit);
        Assert.Equal(7500, ticketLine.TotalMinor);
    }

    [Fact]
    public async Task El_catalogo_indica_que_un_producto_se_vende_por_kilo()
    {
        await TaxRateSeeder.SeedIfEmptyAsync(_db);

        var iva = await _db.TaxRates.FirstAsync();
        var settings = new SettingsService(_db, TimeProvider.System);
        var admin = new CatalogAdminService(_db, settings);

        await admin.CreateAsync(
            new ProductInput(
                "Carne de res",
                null,
                iva.Id,
                false,
                [
                    new VariantInput(
                        null,
                        null,
                        "CARNE-KG",
                        null,
                        2000,
                        Currency.VES,
                        PriceMode.FixedVes,
                        0,
                        SaleUnit.Kilogram),
                ]),
            CancellationToken.None);

        var catalog = new CatalogService(_db, settings);
        var item = (await catalog.SearchAsync("CARNE-KG", null, 5, CancellationToken.None)).Single();

        Assert.Equal("Kilogram", item.SaleUnit);
    }

    [Fact]
    public async Task Cobrar_crea_venta_evento_y_cierra_el_carrito_en_una_sola_operacion()
    {
        await CatalogSeeder.SeedIfEmptyAsync(_db);

        var cafe = await _db.ProductVariants.SingleAsync(x => x.Sku == "CAF-250");
        var pan = await _db.ProductVariants.SingleAsync(x => x.Sku == "PAN-CAM");

        var carts = CrearServicio();
        await carts.AddVariantAsync(Terminal, cafe.Id, Quantity.Scale, CancellationToken.None);
        await carts.AddVariantAsync(Terminal, pan.Id, Quantity.Scale, CancellationToken.None);

        var sale = await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(11350)], CancellationToken.None);

        Assert.Equal(11350, sale.TotalMinor);
        Assert.Equal(1, await _db.Sales.CountAsync());
        Assert.Equal(1, await _db.Outbox.CountAsync());
        Assert.Equal(1, await _db.SalePayments.CountAsync());

        var movimiento = await _db.CashMovements.SingleAsync(x => x.Kind == CashMovementKind.Sale);
        Assert.Equal(11350, movimiento.AmountMinor);

        var cart = await _db.Carts.Include(x => x.Lines).SingleAsync();
        Assert.Equal(CartStatus.Completed, cart.Status);
        Assert.Equal(sale.Id, cart.CompletedSaleId);

        Assert.Null(await carts.GetAsync(Terminal, CancellationToken.None));
    }

    [Fact]
    public async Task Cobrar_un_carrito_vacio_falla()
    {
        var carts = CrearServicio();

        var pagoVacio = await EfectivoAsync(1000);

        await Assert.ThrowsAsync<EmptyCartException>(() =>
            carts.CheckoutAsync(Terminal, Caja, [pagoVacio], CancellationToken.None));

        Assert.Equal(0, await _db.Sales.CountAsync());
    }

    [Fact]
    public async Task Sin_pagos_no_se_cobra()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 5000, "Importe libre", CancellationToken.None);

        await Assert.ThrowsAsync<PaymentRequiredException>(() =>
            carts.CheckoutAsync(Terminal, Caja, [], CancellationToken.None));

        Assert.NotNull(await carts.GetAsync(Terminal, CancellationToken.None));
    }

    [Fact]
    public async Task Pagar_menos_del_total_se_rechaza_y_el_carrito_sigue_abierto()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 5000, "Importe libre", CancellationToken.None);

        var pagoCorto = await EfectivoAsync(3000);

        var ex = await Assert.ThrowsAsync<InsufficientPaymentException>(() =>
            carts.CheckoutAsync(Terminal, Caja, [pagoCorto], CancellationToken.None));

        Assert.Equal(5000, ex.RequiredMinor);
        Assert.Equal(3000, ex.PaidMinor);
        Assert.NotNull(await carts.GetAsync(Terminal, CancellationToken.None));
        Assert.Equal(0, await _db.Sales.CountAsync());
    }

    [Fact]
    public async Task El_vuelto_se_calcula_y_se_asigna_al_efectivo()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 3500, "Importe libre", CancellationToken.None);

        await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(5000)], CancellationToken.None);

        var payment = await _db.SalePayments.SingleAsync();
        Assert.Equal(5000, payment.AmountMinor);
        Assert.Equal(1500, payment.ChangeMinor);
        Assert.Equal("cash_ves", payment.MethodCode);
    }

    [Fact]
    public async Task El_vuelto_exige_efectivo()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 3500, "Importe libre", CancellationToken.None);

        var movil = await _db.PaymentMethods.SingleAsync(x => x.Code == "pago_movil");
        var pago = new PaymentRequest(movil.Id, 5000, "REF-123");

        await Assert.ThrowsAsync<ChangeRequiresCashException>(() =>
            carts.CheckoutAsync(Terminal, Caja, [pago], CancellationToken.None));
    }

    [Fact]
    public async Task Se_puede_pagar_con_un_metodo_no_efectivo_si_el_importe_es_exacto()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 3500, "Importe libre", CancellationToken.None);

        var movil = await _db.PaymentMethods.SingleAsync(x => x.Code == "pago_movil");
        var pago = new PaymentRequest(movil.Id, 3500, "REF-999");

        await carts.CheckoutAsync(Terminal, Caja, [pago], CancellationToken.None);

        var payment = await _db.SalePayments.SingleAsync();
        Assert.Equal("pago_movil", payment.MethodCode);
        Assert.Equal("REF-999", payment.Reference);
        Assert.Equal(0, payment.ChangeMinor);
    }

    [Fact]
    public async Task Un_medio_de_pago_inexistente_se_rechaza()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 2000, "Importe libre", CancellationToken.None);

        await Assert.ThrowsAsync<PaymentMethodNotFoundException>(() =>
            carts.CheckoutAsync(Terminal, Caja, [new PaymentRequest(Guid.CreateVersion7(), 2000, null)], CancellationToken.None));
    }

    [Fact]
    public async Task Sin_turno_abierto_no_se_puede_cobrar()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync("T-SIN-TURNO", Currency.VES, 5000, "Importe libre", CancellationToken.None);

        await Assert.ThrowsAsync<NoOpenShiftException>(() =>
            carts.CheckoutAsync("T-SIN-TURNO", Caja, [new PaymentRequest(Guid.CreateVersion7(), 5000, null)], CancellationToken.None));
    }

    [Fact]
    public async Task El_vuelto_no_entra_a_la_gaveta()
    {
        var carts = CrearServicio();
        await carts.AddFreeAmountAsync(Terminal, Currency.VES, 3500, "Importe libre", CancellationToken.None);

        await carts.CheckoutAsync(Terminal, Caja, [await EfectivoAsync(5000)], CancellationToken.None);

        var movimiento = await _db.CashMovements
            .Where(x => x.Kind == CashMovementKind.Sale)
            .OrderByDescending(x => x.CreatedAt)
            .FirstAsync();

        // Se cobraron 50,00 y se devolvieron 15,00: a la gaveta entran 35,00.
        Assert.Equal(3500, movimiento.AmountMinor);
    }

    [Fact]
    public async Task Quitar_una_linea_recalcula_el_carrito()
    {
        var carts = CrearServicio();

        var cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 5000, "Uno", CancellationToken.None);
        cart = await carts.AddFreeAmountAsync(Terminal, Currency.VES, 7000, "Dos", CancellationToken.None);

        var after = await carts.RemoveLineAsync(Terminal, cart.Lines[0].Id, CancellationToken.None);

        Assert.NotNull(after);
        Assert.Single(after!.Lines);
        Assert.Equal(7000, after.Lines.Sum(x => x.TotalMinor));
    }

    [Fact]
    public async Task Una_variante_inexistente_no_ensucia_el_carrito()
    {
        var carts = CrearServicio();

        await Assert.ThrowsAsync<VariantNotFoundException>(() =>
            carts.AddVariantAsync(Terminal, Guid.CreateVersion7(), Quantity.Scale, CancellationToken.None));

        Assert.Null(await carts.GetAsync(Terminal, CancellationToken.None));
    }

    [Fact]
    public async Task El_carrito_sobrevive_al_reinicio_del_agente()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cart-{Guid.NewGuid():N}.db");

        try
        {
            var options = new DbContextOptionsBuilder<LocalDbContext>()
                .UseSqlite($"Data Source={path}")
                .Options;

            await using (var first = new LocalDbContext(options))
            {
                await first.Database.EnsureCreatedAsync();
                var carts = CrearServicio(first);
                await carts.AddFreeAmountAsync(Terminal, Currency.VES, 9900, "Importe libre", CancellationToken.None);
            }

            await using (var reopened = new LocalDbContext(options))
            {
                var carts = CrearServicio(reopened);
                var cart = await carts.GetAsync(Terminal, CancellationToken.None);

                Assert.NotNull(cart);
                Assert.Single(cart!.Lines);
                Assert.Equal(9900, cart.Lines.Sum(x => x.TotalMinor));
            }
        }
        finally
        {
            foreach (var suffix in new[] { "", "-wal", "-shm" })
            {
                try
                {
                    File.Delete(path + suffix);
                }
                catch (IOException)
                {
                    // Se limpia en la siguiente corrida.
                }
            }
        }
    }

    private async Task<PaymentRequest> EfectivoAsync(long minor)
    {
        var cash = await _db.PaymentMethods.SingleAsync(x => x.Code == "cash_ves");
        return new PaymentRequest(cash.Id, minor, null);
    }

    private CartService CrearServicio(LocalDbContext? db = null)
    {
        var context = db ?? _db;

        return new CartService(
            context,
            new SaleRecorder(context, TimeProvider.System),
            new SettingsService(context, TimeProvider.System),
            TimeProvider.System);
    }

    public void Dispose()
    {
        _db.Dispose();
        _connection.Dispose();
    }
}
