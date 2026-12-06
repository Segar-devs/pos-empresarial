using System.Text;
using Pos.Hardware.EscPos;
using Pos.Hardware.Printing;

namespace Pos.UnitTests;

public class PrinterTransportTests
{
    [Fact]
    public void Sin_impresora_no_hay_transporte()
    {
        var transport = PrinterTransportFactory.Create(new PrinterOptions { Kind = PrinterKind.Disabled });

        Assert.Null(transport);
    }

    [Fact]
    public void El_modo_archivo_escribe_a_la_carpeta_indicada()
    {
        var directory = Path.Combine(Path.GetTempPath(), "pos-prints-test");

        var transport = PrinterTransportFactory.Create(new PrinterOptions
        {
            Kind = PrinterKind.File,
            Address = directory,
        });

        Assert.NotNull(transport);
        Assert.Contains(directory, transport.Describe());
        Assert.Contains("Archivo", transport.Describe());
    }

    [Theory]
    [InlineData("192.168.1.50:9100", "Red 192.168.1.50:9100")]
    [InlineData("impresora.local", "Red impresora.local:9100")]
    [InlineData("", "Red 127.0.0.1:9100")]
    public void La_impresora_de_red_usa_el_puerto_9100_si_no_se_indica(string address, string expected)
    {
        var transport = PrinterTransportFactory.Create(new PrinterOptions
        {
            Kind = PrinterKind.Network,
            Address = address,
        });

        Assert.NotNull(transport);
        Assert.Equal(expected, transport.Describe());
    }

    [Fact]
    public void El_modo_serie_sin_puerto_no_crea_transporte()
    {
        var transport = PrinterTransportFactory.Create(new PrinterOptions
        {
            Kind = PrinterKind.Serial,
            Address = "",
        });

        Assert.Null(transport);
    }

    [Fact]
    public void La_vista_previa_del_ticket_se_puede_leer()
    {
        var payload = EscPosTicketEncoder.EncodeTest("Bodega La Esquina", "T-0001", DateTimeOffset.Now);

        var preview = PrinterTransportFactory.Preview(payload);

        Assert.Contains("Prueba de impresora", preview);
        Assert.Contains("Caja T-0001", preview);
        Assert.Contains("Bodega La Esquina", preview);
    }

    [Fact]
    public async Task El_cajon_suma_su_comando_al_ticket()
    {
        var service = new PrinterService(new PrinterOptions
        {
            Kind = PrinterKind.File,
            Address = Path.Combine(Path.GetTempPath(), $"pos-prints-{Guid.NewGuid():N}"),
            OpenDrawer = true,
        });

        var ticket = EscPosTicketEncoder.EncodeTest("Bodega La Esquina", "T-0001", DateTimeOffset.Now);

        var sent = await service.PrintAsync(ticket, CancellationToken.None);

        // Cinco bytes del comando ESC p 0 para abrir el cajón al final del ticket.
        Assert.Equal(ticket.Length + 5, sent);
    }

    [Fact]
    public async Task Una_impresora_apagada_se_informa_como_error_sin_tumbar_la_venta()
    {
        // Puerto cerrado: la conexión se rechaza y el servicio devuelve el fallo.
        var service = new PrinterService(new PrinterOptions
        {
            Kind = PrinterKind.Network,
            Address = "127.0.0.1:1",
            TimeoutMs = 500,
        });

        await Assert.ThrowsAnyAsync<Exception>(
            () => service.PrintAsync([0x1B, 0x40], CancellationToken.None));

        var status = service.Status();

        Assert.False(string.IsNullOrWhiteSpace(status.LastError));
        Assert.Null(status.LastSentAt);
    }

    [Fact]
    public async Task Sin_impresora_configurada_imprimir_avisa_y_no_finge()
    {
        var service = new PrinterService(new PrinterOptions { Kind = PrinterKind.Disabled });

        Assert.False(service.Enabled);
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => service.PrintAsync([0x1B, 0x40], CancellationToken.None));
    }
}
