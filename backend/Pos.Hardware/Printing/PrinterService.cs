namespace Pos.Hardware.Printing;

public sealed record PrinterStatus(
    bool Enabled,
    string Kind,
    string Target,
    DateTimeOffset? LastSentAt,
    string? LastError);

/// <summary>
/// Envía tickets a la impresora configurada y recuerda cómo fue el último intento.
/// </summary>
/// <remarks>
/// Si no hay impresora configurada el POS sigue funcionando: la interfaz imprime con el diálogo
/// del sistema. Un fallo de impresión nunca bloquea una venta.
/// </remarks>
public sealed class PrinterService(PrinterOptions options)
{
    /// <summary>Comando ESC/POS que abre el cajón portamonedas conectado a la impresora.</summary>
    private static readonly byte[] DrawerKick = [0x1B, 0x70, 0x00, 0x19, 0xFA];

    private readonly IPrinterTransport? _transport = PrinterTransportFactory.Create(options);
    private readonly Lock _gate = new();

    private DateTimeOffset? _lastSentAt;
    private string? _lastError;

    public bool Enabled => _transport is not null;

    public int Width => Math.Clamp(options.Width, 32, 48);

    public string Target => _transport?.Describe() ?? "sin impresora";

    /// <summary>Abre la gaveta sin imprimir nada. Es el botón de "dar vuelto".</summary>
    public async Task OpenDrawerAsync(CancellationToken cancellationToken)
    {
        if (_transport is null)
        {
            throw new InvalidOperationException("No hay impresora configurada en esta caja.");
        }

        try
        {
            await _transport.SendAsync(DrawerKick, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                _lastError = null;
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            lock (_gate)
            {
                _lastError = "La impresora no respondió a tiempo.";
            }

            throw new TimeoutException("La impresora no respondió a tiempo.");
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _lastError = ex.Message;
            }

            throw;
        }
    }

    public PrinterStatus Status()
    {
        lock (_gate)
        {
            return new PrinterStatus(
                Enabled,
                options.Kind.ToString(),
                Target,
                _lastSentAt,
                _lastError);
        }
    }

    /// <summary>Envía los bytes. Devuelve cuántos se enviaron; lanza si no hay impresora o falla.</summary>
    public async Task<int> PrintAsync(byte[] payload, CancellationToken cancellationToken)
    {
        if (_transport is null)
        {
            throw new InvalidOperationException("No hay impresora configurada en esta caja.");
        }

        var bytes = options.OpenDrawer ? [.. payload, .. DrawerKick] : payload;

        try
        {
            await _transport.SendAsync(bytes, cancellationToken).ConfigureAwait(false);

            lock (_gate)
            {
                _lastSentAt = DateTimeOffset.Now;
                _lastError = null;
            }

            return bytes.Length;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            // Se agotó el tiempo de espera del transporte: la impresora no contestó.
            lock (_gate)
            {
                _lastError = "La impresora no respondió a tiempo.";
            }

            throw new TimeoutException("La impresora no respondió a tiempo.");
        }
        catch (Exception ex)
        {
            lock (_gate)
            {
                _lastError = ex.Message;
            }

            throw;
        }
    }
}
