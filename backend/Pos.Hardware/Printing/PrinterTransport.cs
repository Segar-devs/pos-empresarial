using System.Net.Sockets;
using System.Text;

namespace Pos.Hardware.Printing;

/// <summary>Destino de los bytes ESC/POS. Se abstrae para poder probar sin impresora.</summary>
public interface IPrinterTransport
{
    /// <summary>Descripción legible del destino, para mostrarla en diagnóstico.</summary>
    string Describe();

    Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken);
}

/// <summary>
/// Guarda el ticket como archivo binario. Es el modo de prueba: permite ver exactamente lo que se
/// habría enviado a la impresora, sin tener una.
/// </summary>
public sealed class FilePrinterTransport(string directory) : IPrinterTransport
{
    private const int Keep = 30;

    public string Describe() => $"Archivo en {directory}";

    public async Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(directory);

        var name = $"ticket-{DateTime.Now:yyyyMMdd-HHmmss-fff}.bin";
        var path = Path.Combine(directory, name);

        await File.WriteAllBytesAsync(path, payload.ToArray(), cancellationToken).ConfigureAwait(false);

        // No crecer sin límite: se conservan los últimos treinta.
        foreach (var old in Directory
                     .EnumerateFiles(directory, "ticket-*.bin")
                     .OrderByDescending(File.GetLastWriteTimeUtc)
                     .Skip(Keep))
        {
            try
            {
                File.Delete(old);
            }
            catch (IOException)
            {
                // Si otro proceso lo tiene abierto, se limpia en la próxima impresión.
            }
        }
    }
}

/// <summary>Impresora de red: envía los bytes al puerto 9100 (RAW).</summary>
public sealed class NetworkPrinterTransport(string host, int port, int timeoutMs) : IPrinterTransport
{
    public string Describe() => $"Red {host}:{port}";

    public async Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        using var client = new TcpClient();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(timeoutMs);

        await client.ConnectAsync(host, port, timeout.Token).ConfigureAwait(false);

        await using var stream = client.GetStream();
        await stream.WriteAsync(payload, timeout.Token).ConfigureAwait(false);
        await stream.FlushAsync(timeout.Token).ConfigureAwait(false);
    }
}

/// <summary>Impresora serie (o USB que se monta como puerto COM).</summary>
public sealed class SerialPrinterTransport(string portName, int baudRate, int timeoutMs) : IPrinterTransport
{
    public string Describe() => $"Serie {portName} a {baudRate} baudios";

    public Task SendAsync(ReadOnlyMemory<byte> payload, CancellationToken cancellationToken)
    {
        using var port = new System.IO.Ports.SerialPort(portName, baudRate)
        {
            WriteTimeout = timeoutMs,
            ReadTimeout = timeoutMs,
        };

        port.Open();
        port.Write(payload.ToArray(), 0, payload.Length);
        port.BaseStream.Flush();

        return Task.CompletedTask;
    }
}

/// <summary>Fábrica de transportes a partir de la configuración.</summary>
public static class PrinterTransportFactory
{
    public static IPrinterTransport? Create(PrinterOptions options)
    {
        var address = options.Address.Trim();

        return options.Kind switch
        {
            PrinterKind.File => new FilePrinterTransport(
                string.IsNullOrWhiteSpace(address) ? Path.Combine(".local", "prints") : address),

            PrinterKind.Network => CreateNetwork(address, options.TimeoutMs),

            PrinterKind.Serial when !string.IsNullOrWhiteSpace(address) =>
                new SerialPrinterTransport(address, 9600, options.TimeoutMs),

            _ => null,
        };
    }

    private static IPrinterTransport CreateNetwork(string address, int timeoutMs)
    {
        var parts = address.Split(':', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        var host = parts.Length > 0 ? parts[0] : "127.0.0.1";
        var port = parts.Length > 1 && int.TryParse(parts[1], out var parsed) ? parsed : 9100;

        return new NetworkPrinterTransport(host, port, timeoutMs);
    }

    /// <summary>Vista legible del ticket para diagnóstico (CP437, sin comandos).</summary>
    public static string Preview(byte[] payload)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

        try
        {
            return Encoding.GetEncoding(437).GetString(payload);
        }
        catch (NotSupportedException)
        {
            return Encoding.ASCII.GetString(payload);
        }
    }
}
