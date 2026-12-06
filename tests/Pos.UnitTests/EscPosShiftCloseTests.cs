using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Hardware.EscPos;
using Pos.Hardware.Printing;

namespace Pos.UnitTests;

public class EscPosShiftCloseTests
{
    private static ShiftCloseDocument Close(long counted, long? difference = null) => new(
        "Bodega La Esquina",
        "J-12345678-9",
        "T-0001",
        Guid.Parse("0199bbbb-cccc-7ddd-8eee-ffff00001111"),
        "Ana",
        "Ana",
        new DateTimeOffset(2026, 11, 21, 8, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 11, 21, 18, 0, 0, TimeSpan.Zero),
        10000,
        50000,
        1500,
        5000,
        2000,
        55500,
        counted,
        difference ?? counted - 55500,
        12,
        120000,
        1,
        1500,
        "Sin novedades",
        Currency.VES);

    [Fact]
    public void El_cierre_lleva_el_arqueo_y_la_firma()
    {
        var preview = PrinterTransportFactory.Preview(EscPosTicketEncoder.EncodeShiftClose(Close(55500)));

        Assert.Contains("CIERRE DE CAJA", preview);
        Assert.Contains("Bodega La Esquina", preview);
        Assert.Contains("Fondo inicial", preview);
        Assert.Contains("Esperado", preview);
        Assert.Contains("Contado", preview);
        Assert.Contains("Firma", preview);
        Assert.Contains("Devoluciones efectivo", preview);
    }

    [Fact]
    public void Un_faltante_se_imprime_como_faltante()
    {
        var preview = PrinterTransportFactory.Preview(EscPosTicketEncoder.EncodeShiftClose(Close(50000)));

        Assert.Contains("Faltante", preview);
    }

    [Fact]
    public void Un_sobrante_se_imprime_como_sobrante()
    {
        var preview = PrinterTransportFactory.Preview(EscPosTicketEncoder.EncodeShiftClose(Close(60000)));

        Assert.Contains("Sobrante", preview);
    }

    [Fact]
    public void Un_ticket_de_devolucion_se_identifica_y_cita_el_original()
    {
        var ticket = new TicketDocument(
            "Bodega La Esquina",
            "T-0001",
            "Ana",
            DateTimeOffset.Now,
            Guid.Parse("0199bbbb-cccc-7ddd-8eee-ffff00002222"),
            [new TicketLine("Café", 1000, 9000, 9000)],
            9000,
            0,
            9000,
            [new TicketPayment("Efectivo Bs", 9000, 0)],
            Currency.VES,
            Kind: SaleKind.Return,
            OriginalSaleId: Guid.Parse("0199bbbb-cccc-7ddd-8eee-ffff00001111"),
            DiscountMinor: 1000,
            ReturnReason: "Producto dañado");

        var preview = PrinterTransportFactory.Preview(EscPosTicketEncoder.Encode(ticket));

        Assert.Contains("DEVOLUCION", preview);
        Assert.Contains("Del ticket", preview);
        Assert.Contains("Nota", preview);
    }

    [Fact]
    public void El_ticket_usa_hora_de_12_horas()
    {
        var local = new DateTime(2026, 11, 21, 15, 45, 0, DateTimeKind.Unspecified);
        var when = new DateTimeOffset(local, TimeZoneInfo.Local.GetUtcOffset(local));

        var ticket = new TicketDocument(
            "Bodega La Esquina",
            "T-0001",
            "Ana",
            when,
            Guid.NewGuid(),
            [new TicketLine("Café", 1000, 9000, 9000)],
            9000,
            0,
            9000,
            [new TicketPayment("Efectivo Bs", 9000, 0)],
            Currency.VES);

        var preview = PrinterTransportFactory.Preview(EscPosTicketEncoder.Encode(ticket));

        Assert.Contains("03:45 PM", preview);
        Assert.DoesNotContain("15:45", preview);
    }

    [Fact]
    public void Una_linea_con_descuento_muestra_el_porcentaje()
    {
        var ticket = new TicketDocument(
            "Bodega La Esquina",
            "T-0001",
            "Ana",
            DateTimeOffset.Now,
            Guid.NewGuid(),
            [new TicketLine("Café", 1000, 10000, 9000, DiscountMinor: 1000, DiscountBasisPoints: 1000)],
            9000,
            0,
            9000,
            [new TicketPayment("Efectivo Bs", 9000, 0)],
            Currency.VES);

        var preview = PrinterTransportFactory.Preview(EscPosTicketEncoder.Encode(ticket));

        Assert.Contains("(-10%)", preview);
    }

    [Fact]
    public async Task El_boton_de_cajon_envia_solo_el_comando()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"pos-drawer-{Guid.NewGuid():N}");

        var service = new PrinterService(new PrinterOptions
        {
            Kind = PrinterKind.File,
            Address = directory,
        });

        await service.OpenDrawerAsync(CancellationToken.None);

        var file = Directory.GetFiles(directory, "ticket-*.bin").Single();
        var bytes = File.ReadAllBytes(file);

        Assert.Equal([0x1B, 0x70, 0x00, 0x19, 0xFA], bytes);

        Directory.Delete(directory, recursive: true);
    }
}
