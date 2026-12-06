using System.Text;
using Pos.Domain.Common;
using Pos.Domain.Sales;
using Pos.Hardware.EscPos;

namespace Pos.UnitTests;

public class EscPosTicketEncoderTests
{
    private static TicketDocument Ticket() => new(
        "Bodega La Esquina",
        "T-0001",
        "Ana",
        new DateTimeOffset(2026, 11, 15, 14, 30, 0, TimeSpan.Zero),
        Guid.Parse("0199bbbb-cccc-7ddd-8eee-ffff00001111"),
        [
            new TicketLine("Café molido 250 g", 1000, 7850, 7850),
            new TicketLine("Pan campesino", 1000, 3500, 3500),
        ],
        9767,
        1583,
        11350,
        [new TicketPayment("Efectivo Bs", 12000, 650)],
        Currency.VES,
        BusinessTaxId: "J-12345678-9",
        BusinessAddress: "Av. Principal, local 4",
        BusinessPhone: "0414-0000000",
        Footer: "Gracias por su compra");

    [Fact]
    public void Empieza_inicializando_la_impresora()
    {
        var bytes = EscPosTicketEncoder.Encode(Ticket());

        Assert.True(bytes.Length > 4);
        Assert.Equal(0x1B, bytes[0]);
        Assert.Equal(0x40, bytes[1]);
    }

    [Fact]
    public void Corta_el_papel_al_final()
    {
        var bytes = EscPosTicketEncoder.Encode(Ticket());

        Assert.Equal(0x1D, bytes[^3]);
        Assert.Equal(0x56, bytes[^2]);
        Assert.Equal(0x00, bytes[^1]);
    }

    [Fact]
    public void Incluye_productos_totales_y_vuelto()
    {
        var text = Decode(EscPosTicketEncoder.Encode(Ticket()));

        Assert.Contains("Café molido 250 g", text);
        Assert.Contains("Pan campesino", text);
        Assert.Contains("TOTAL", text);
        Assert.Contains("Efectivo Bs", text);
        Assert.Contains("Vuelto", text);
        Assert.Contains("Gracias por su compra", text);
    }

    [Fact]
    public void Imprime_los_datos_fiscales_del_negocio()
    {
        var text = Decode(EscPosTicketEncoder.Encode(Ticket()));

        Assert.Contains("Bodega La Esquina", text);
        Assert.Contains("J-12345678-9", text);
        Assert.Contains("Av. Principal", text);
        Assert.Contains("0414-0000000", text);
    }

    [Fact]
    public void El_pie_del_ticket_sale_de_los_ajustes()
    {
        var text = Decode(EscPosTicketEncoder.Encode(Ticket() with { Footer = "Vuelva pronto" }));

        Assert.Contains("Vuelva pronto", text);
        Assert.DoesNotContain("Gracias por su compra", text);
    }

    [Fact]
    public void Imprime_la_tasa_con_la_que_se_cobro()
    {
        var ticket = Ticket() with
        {
            Rates = [new TicketRate("BcvUsd", 36.5432m, 3)],
        };

        var text = Decode(EscPosTicketEncoder.Encode(ticket));

        Assert.Contains("Tasa BCV USD", text);
        Assert.Contains("36.5432", text);
    }

    [Fact]
    public void Respeta_el_ancho_del_papel()
    {
        var ticket = Ticket();
        var ancho58 = EscPosTicketEncoder.Encode(ticket, width: 32);
        var ancho80 = EscPosTicketEncoder.Encode(ticket, width: 48);

        Assert.True(ancho80.Length >= ancho58.Length);
    }

    [Fact]
    public void Un_producto_con_nombre_largo_se_parte_en_varias_lineas()
    {
        var ticket = Ticket() with
        {
            Lines = [new TicketLine("Detergente líquido concentrado para ropa de 3 litros", 1000, 12000, 12000)],
        };

        var text = Decode(EscPosTicketEncoder.Encode(ticket, width: 32));

        Assert.Contains("Detergente", text);
        Assert.Contains("litros", text);
    }

    private static string Decode(byte[] bytes)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(437).GetString(bytes);
    }

    [Fact]
    public void El_documento_calcula_el_vuelto_total()
    {
        Assert.Equal(650, Ticket().ChangeMinor);
    }
}
