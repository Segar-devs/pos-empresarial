namespace Pos.Hardware.Printing;

/// <summary>Cómo llega el ticket a la impresora.</summary>
public enum PrinterKind
{
    /// <summary>Sin impresora: la interfaz usa el diálogo del sistema.</summary>
    Disabled = 0,

    /// <summary>Escribe el ticket a un archivo: sirve para probar sin hardware.</summary>
    File = 1,

    /// <summary>Impresora de red en el puerto 9100 (la más común en térmicas).</summary>
    Network = 2,

    /// <summary>Impresora conectada a un puerto serie o USB que se monta como COM.</summary>
    Serial = 3,
}

/// <summary>Configuración de la impresora térmica de esta caja.</summary>
public sealed class PrinterOptions
{
    public PrinterKind Kind { get; set; } = PrinterKind.Disabled;

    /// <summary>Archivo: carpeta. Red: `host:9100`. Serie: `COM3`.</summary>
    public string Address { get; set; } = string.Empty;

    /// <summary>Ancho del papel en columnas: 42 para 80 mm, 32 para 58 mm.</summary>
    public int Width { get; set; } = 42;

    /// <summary>Abre el cajón portamonedas al imprimir.</summary>
    public bool OpenDrawer { get; set; }

    public int TimeoutMs { get; set; } = 3000;
}
