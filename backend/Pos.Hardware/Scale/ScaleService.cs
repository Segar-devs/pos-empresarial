using System.Globalization;
using System.Text.RegularExpressions;

namespace Pos.Hardware.Scale;

/// <summary>Origen del peso.</summary>
public enum ScaleKind
{
    /// <summary>Sin báscula: el cajero teclea el peso.</summary>
    None = 0,

    /// <summary>Báscula simulada: el peso se fija por API para probar sin hardware.</summary>
    Simulated = 1,

    /// <summary>Báscula conectada a un puerto serie o USB que se monta como COM.</summary>
    Serial = 2,
}

public sealed class ScaleOptions
{
    public ScaleKind Kind { get; set; } = ScaleKind.None;

    public string Port { get; set; } = "COM3";

    public int BaudRate { get; set; } = 9600;

    /// <summary>Unidad que envía la báscula: `kg` o `g`.</summary>
    public string Unit { get; set; } = "kg";

    public int TimeoutMs { get; set; } = 1500;
}

public sealed class ScaleException(string message) : Exception(message);

/// <summary>
/// Interpreta la línea que manda una báscula. Los protocolos varían, pero casi todos incluyen un
/// número con coma o punto; se toma el primero y se convierte a gramos.
/// </summary>
public static class ScaleParser
{
    private static readonly Regex Number = new(@"(-?\d+(?:[.,]\d+)?)", RegexOptions.Compiled);

    public static long? Parse(string? line, string unit)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return null;
        }

        var match = Number.Match(line);

        if (!match.Success)
        {
            return null;
        }

        var text = match.Groups[1].Value.Replace(',', '.');

        if (!decimal.TryParse(text, NumberStyles.Number, CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        var grams = string.Equals(unit, "g", StringComparison.OrdinalIgnoreCase)
            ? value
            : value * 1000m;

        var rounded = (long)decimal.Round(grams, 0, MidpointRounding.AwayFromZero);

        // Menos de un gramo o más de 500 kg no es una venta: es un error de lectura.
        return rounded is > 0 and <= 500_000 ? rounded : null;
    }
}

/// <summary>
/// Lectura del peso. Con <see cref="ScaleKind.Simulated"/> el peso se fija desde la API, así se
/// puede probar todo el flujo sin conectar una báscula.
/// </summary>
public sealed class ScaleService(ScaleOptions options)
{
    private long _simulatedGrams = -1;

    public bool Enabled => options.Kind != ScaleKind.None;

    public string Kind => options.Kind.ToString();

    public string Target => options.Kind switch
    {
        ScaleKind.Simulated => "Báscula simulada",
        ScaleKind.Serial => $"Serie {options.Port} a {options.BaudRate} baudios",
        _ => "sin báscula",
    };

    /// <summary>Fija el peso que devolverá la báscula simulada.</summary>
    public void Simulate(long grams)
    {
        if (options.Kind != ScaleKind.Simulated)
        {
            throw new ScaleException("La báscula de esta caja no es simulada.");
        }

        if (grams is <= 0 or > 500_000)
        {
            throw new ScaleException("El peso debe estar entre 1 gramo y 500 kilos.");
        }

        Interlocked.Exchange(ref _simulatedGrams, grams);
    }

    public async Task<long> ReadAsync(CancellationToken cancellationToken)
    {
        switch (options.Kind)
        {
            case ScaleKind.Simulated:
                {
                    var grams = Interlocked.Read(ref _simulatedGrams);

                    if (grams <= 0)
                    {
                        throw new ScaleException(
                            "La báscula simulada no tiene peso. Envíalo a /local/scale/simulate.");
                    }

                    return grams;
                }

            case ScaleKind.Serial:
                return await ReadSerialAsync(cancellationToken).ConfigureAwait(false);

            default:
                throw new ScaleException("No hay báscula configurada en esta caja.");
        }
    }

    private Task<long> ReadSerialAsync(CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            using var port = new System.IO.Ports.SerialPort(options.Port, options.BaudRate)
            {
                ReadTimeout = options.TimeoutMs,
                NewLine = "\r\n",
            };

            try
            {
                port.Open();

                // Algunas básculas mandan el peso continuamente: se descarta lo viejo.
                port.DiscardInBuffer();

                var line = port.ReadLine();
                var grams = ScaleParser.Parse(line, options.Unit)
                    ?? throw new ScaleException($"No se entendió el peso de la báscula: '{line.Trim()}'.");

                return grams;
            }
            catch (TimeoutException)
            {
                throw new ScaleException("La báscula no respondió a tiempo.");
            }
            finally
            {
                if (port.IsOpen)
                {
                    port.Close();
                }
            }
        }, cancellationToken);
    }
}
