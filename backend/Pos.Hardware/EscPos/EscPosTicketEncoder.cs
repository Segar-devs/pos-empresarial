using System.Globalization;
using System.Text;
using Pos.Domain.Common;
using Pos.Domain.Sales;

namespace Pos.Hardware.EscPos;

/// <summary>
/// Codifica un <see cref="TicketDocument"/> en comandos ESC/POS para impresoras térmicas de
/// 58 mm y 80 mm.
/// </summary>
/// <remarks>
/// <para>
/// No todas las impresoras interpretan los mismos códigos: se usan los comandos universales
/// (inicializar, alinear, negrita, doble alto, cortar). Lo específico de cada fabricante va en un
/// adaptador aparte.
/// </para>
/// <para>
/// El texto se codifica en CP437, que es la página que soportan casi todas. Los caracteres que no
/// existen en esa página se sustituyen, no se pierden líneas.
/// </para>
/// </remarks>
public static class EscPosTicketEncoder
{
    private static readonly byte[] Init = [0x1B, 0x40];
    private static readonly byte[] AlignLeft = [0x1B, 0x61, 0x00];
    private static readonly byte[] AlignCenter = [0x1B, 0x61, 0x01];
    private static readonly byte[] BoldOn = [0x1B, 0x45, 0x01];
    private static readonly byte[] BoldOff = [0x1B, 0x45, 0x00];
    private static readonly byte[] DoubleOn = [0x1D, 0x21, 0x11];
    private static readonly byte[] DoubleOff = [0x1D, 0x21, 0x00];
    private static readonly byte[] Cut = [0x1D, 0x56, 0x00];

    private static readonly Encoding Cp437 = CreateEncoding();

    public static byte[] Encode(TicketDocument ticket, int width = 42)
    {
        ArgumentNullException.ThrowIfNull(ticket);

        var buffer = new List<byte>(2048);

        buffer.AddRange(Init);
        buffer.AddRange(AlignCenter);
        buffer.AddRange(BoldOn);
        buffer.AddRange(DoubleOn);
        buffer.AddRange(Text(ticket.BusinessName));
        buffer.AddRange(DoubleOff);
        buffer.AddRange(BoldOff);
        buffer.AddRange(Text(""));
        buffer.AddRange(Text($"Caja {ticket.TerminalId}"));

        if (!string.IsNullOrWhiteSpace(ticket.BusinessTaxId))
        {
            buffer.AddRange(Text($"RIF: {ticket.BusinessTaxId}"));
        }

        if (!string.IsNullOrWhiteSpace(ticket.BusinessAddress))
        {
            foreach (var row in Wrap(ticket.BusinessAddress, width))
            {
                buffer.AddRange(Text(row));
            }
        }

        if (!string.IsNullOrWhiteSpace(ticket.BusinessPhone))
        {
            buffer.AddRange(Text($"Telf: {ticket.BusinessPhone}"));
        }

        buffer.AddRange(Text(ticket.CreatedAt.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture)));

        if (ticket.IsReturn)
        {
            buffer.AddRange(BoldOn);
            buffer.AddRange(Text("DEVOLUCION"));
            buffer.AddRange(BoldOff);

            if (ticket.OriginalSaleId is { } original)
            {
                buffer.AddRange(Text($"Del ticket {original.ToString("N")[..8].ToUpperInvariant()}"));
            }

            buffer.AddRange(Text($"Nota {ticket.SaleId.ToString("N")[..8].ToUpperInvariant()}"));
        }
        else
        {
            buffer.AddRange(Text($"Ticket {ticket.SaleId.ToString("N")[..8].ToUpperInvariant()}"));
        }

        if (!string.IsNullOrWhiteSpace(ticket.CashierName))
        {
            buffer.AddRange(Text($"Cajero: {ticket.CashierName}"));
        }

        buffer.AddRange(AlignLeft);
        buffer.AddRange(Text(new string('-', width)));

        foreach (var line in ticket.Lines)
        {
            var quantity = $"{Quantity(line.QuantityMilli)}{UnitSuffix(line.SaleUnit)}";
            var discount = line.DiscountBasisPoints > 0
                ? $" (-{line.DiscountBasisPoints / 100m:0.##}%)"
                : string.Empty;

            foreach (var row in Wrap($"{quantity} x {Money(line.UnitPriceMinor, ticket.Currency)}{discount} {line.Description}", width))
            {
                buffer.AddRange(Text(row));
            }

            buffer.AddRange(Text(Aligned(string.Empty, Money(line.TotalMinor, ticket.Currency), width)));
        }

        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(Text(Aligned("Subtotal", Money(ticket.NetMinor, ticket.Currency), width)));
        buffer.AddRange(Text(Aligned("Impuestos", Money(ticket.TaxMinor, ticket.Currency), width)));
        buffer.AddRange(BoldOn);
        buffer.AddRange(Text(Aligned("TOTAL", Money(ticket.TotalMinor, ticket.Currency), width)));
        buffer.AddRange(BoldOff);

        if (ticket.ReferenceUsdMinor is { } referenceUsd)
        {
            buffer.AddRange(Text(Aligned("Ref. USD", Money(referenceUsd, Currency.USD), width)));
        }

        foreach (var payment in ticket.Payments)
        {
            buffer.AddRange(Text(Aligned(payment.MethodName, Money(payment.AmountMinor, ticket.Currency), width)));

            if (payment.ChangeMinor > 0)
            {
                buffer.AddRange(Text(Aligned("  Vuelto", Money(payment.ChangeMinor, ticket.Currency), width)));
            }
        }

        if (ticket.Rates is { Count: > 0 } rates)
        {
            buffer.AddRange(Text(new string('-', width)));

            foreach (var rate in rates)
            {
                var label = rate.Source switch
                {
                    "BcvUsd" => "Tasa BCV USD",
                    "BcvEur" => "Tasa BCV EUR",
                    _ => "Tasa BCV",
                };

                buffer.AddRange(Text(Aligned(
                    label,
                    rate.Rate.ToString("0.####", CultureInfo.InvariantCulture),
                    width)));
            }
        }

        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(AlignCenter);

        if (!string.IsNullOrWhiteSpace(ticket.Footer))
        {
            foreach (var row in Wrap(ticket.Footer, width))
            {
                buffer.AddRange(Text(row));
            }
        }

        buffer.AddRange(Text(""));
        buffer.AddRange(Text(""));
        buffer.AddRange(Cut);

        return buffer.ToArray();
    }

    private static string Quantity(long milli) =>
        (milli / 1000m).ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>Ticket corto de prueba: sirve para ajustar la impresora sin vender nada.</summary>
    public static byte[] EncodeTest(string businessName, string terminalId, DateTimeOffset when, int width = 42)
    {
        var buffer = new List<byte>(256);

        buffer.AddRange(Init);
        buffer.AddRange(AlignCenter);
        buffer.AddRange(BoldOn);
        buffer.AddRange(DoubleOn);
        buffer.AddRange(Text(businessName));
        buffer.AddRange(DoubleOff);
        buffer.AddRange(BoldOff);
        buffer.AddRange(Text("Prueba de impresora"));
        buffer.AddRange(Text($"Caja {terminalId}"));
        buffer.AddRange(Text(when.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture)));
        buffer.AddRange(AlignLeft);
        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(Text("Si lee esto, el ancho y la letra estan bien."));
        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(Text(""));
        buffer.AddRange(Text(""));
        buffer.AddRange(Cut);

        return buffer.ToArray();
    }

    /// <summary>Cierre de turno para firmar la entrega de la gaveta.</summary>
    public static byte[] EncodeShiftClose(ShiftCloseDocument document, int width = 42)
    {
        ArgumentNullException.ThrowIfNull(document);

        var buffer = new List<byte>(1024);
        var currency = document.Currency;

        buffer.AddRange(Init);
        buffer.AddRange(AlignCenter);
        buffer.AddRange(BoldOn);
        buffer.AddRange(DoubleOn);
        buffer.AddRange(Text("CIERRE DE CAJA"));
        buffer.AddRange(DoubleOff);
        buffer.AddRange(Text(document.BusinessName));
        buffer.AddRange(BoldOff);

        if (!string.IsNullOrWhiteSpace(document.BusinessTaxId))
        {
            buffer.AddRange(Text($"RIF: {document.BusinessTaxId}"));
        }

        buffer.AddRange(Text($"Caja {document.TerminalId}"));
        buffer.AddRange(Text($"Turno {document.SessionId.ToString("N")[..8].ToUpperInvariant()}"));
        buffer.AddRange(AlignLeft);
        buffer.AddRange(Text(new string('-', width)));

        buffer.AddRange(Text(Aligned("Apertura", document.OpenedAt.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture), width)));
        buffer.AddRange(Text(Aligned("Cierre", document.ClosedAt?.ToLocalTime().ToString("dd/MM/yyyy hh:mm tt", CultureInfo.InvariantCulture) ?? "--", width)));
        buffer.AddRange(Text(Aligned("Abrio", document.OpenedByName, width)));

        if (!string.IsNullOrWhiteSpace(document.ClosedByName))
        {
            buffer.AddRange(Text(Aligned("Cerro", document.ClosedByName, width)));
        }

        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(Text(Aligned("Fondo inicial", Money(document.OpeningFloatMinor, currency), width)));
        buffer.AddRange(Text(Aligned("Ventas en efectivo", Money(document.CashSalesMinor, currency), width)));

        if (document.CashReturnsMinor > 0)
        {
            buffer.AddRange(Text(Aligned("Devoluciones efectivo", "-" + Money(document.CashReturnsMinor, currency), width)));
        }

        if (document.WithdrawalsMinor > 0)
        {
            buffer.AddRange(Text(Aligned("Retiros", "-" + Money(document.WithdrawalsMinor, currency), width)));
        }

        if (document.DepositsMinor > 0)
        {
            buffer.AddRange(Text(Aligned("Entradas", Money(document.DepositsMinor, currency), width)));
        }
        buffer.AddRange(BoldOn);
        buffer.AddRange(Text(Aligned("Esperado", Money(document.ExpectedCashMinor, currency), width)));
        buffer.AddRange(BoldOff);

        if (document.CountedMinor is { } counted)
        {
            buffer.AddRange(Text(Aligned("Contado", Money(counted, currency), width)));

            var difference = document.DifferenceMinor ?? counted - document.ExpectedCashMinor;

            buffer.AddRange(Text(Aligned(
                difference == 0 ? "Diferencia" : difference < 0 ? "Faltante" : "Sobrante",
                Money(Math.Abs(difference), currency),
                width)));
        }

        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(Text(Aligned($"Ventas ({document.SalesCount})", Money(document.SalesTotalMinor, currency), width)));

        if (document.ReturnsCount > 0)
        {
            buffer.AddRange(Text(Aligned($"Devoluciones ({document.ReturnsCount})", "-" + Money(document.ReturnsTotalMinor, currency), width)));
        }

        if (!string.IsNullOrWhiteSpace(document.Notes))
        {
            buffer.AddRange(Text(new string('-', width)));

            foreach (var row in Wrap($"Notas: {document.Notes}", width))
            {
                buffer.AddRange(Text(row));
            }
        }

        buffer.AddRange(Text(new string('-', width)));
        buffer.AddRange(Text("Firma: ______________________"));
        buffer.AddRange(Text(""));
        buffer.AddRange(Text(""));
        buffer.AddRange(Cut);

        return buffer.ToArray();
    }

    private static string UnitSuffix(Pos.Domain.Catalog.SaleUnit unit) =>
        unit == Pos.Domain.Catalog.SaleUnit.Kilogram ? " kg" : string.Empty;

    private static string Money(long minor, Currency currency)
    {
        var symbol = currency switch
        {
            Currency.USD => "$",
            Currency.EUR => "EUR",
            _ => "Bs",
        };

        return $"{symbol} {(minor / 100m).ToString("#,##0.00", CultureInfo.InvariantCulture)}";
    }

    /// <summary>Texto a la izquierda y importe a la derecha, dentro del ancho del papel.</summary>
    private static string Aligned(string left, string right, int width)
    {
        var space = width - left.Length - right.Length;

        if (space < 1)
        {
            return $"{left} {right}";
        }

        return left + new string(' ', space) + right;
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        if (text.Length <= width)
        {
            yield return text;
            yield break;
        }

        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var current = new StringBuilder();

        foreach (var word in words)
        {
            if (current.Length + word.Length + 1 > width && current.Length > 0)
            {
                yield return current.ToString();
                current.Clear();
            }

            if (current.Length > 0)
            {
                current.Append(' ');
            }

            current.Append(word);
        }

        if (current.Length > 0)
        {
            yield return current.ToString();
        }
    }

    /// <summary>Envuelve el texto en una secuencia ESC/POS y añade el salto de línea.</summary>
    private static byte[] Text(string value)
    {
        var bytes = Cp437.GetBytes(value + "\n");
        return bytes;
    }

    private static Encoding CreateEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        try
        {
            return Encoding.GetEncoding(437);
        }
        catch (NotSupportedException)
        {
            return Encoding.ASCII;
        }
    }
}
