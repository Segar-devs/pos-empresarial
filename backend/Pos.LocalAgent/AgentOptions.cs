namespace Pos.LocalAgent;

/// <summary>Configuración del agente local. Una instancia por caja.</summary>
public sealed class AgentOptions
{
    public const string Section = "Agent";

    /// <summary>Identificador de esta caja. Único en la empresa.</summary>
    public string TerminalId { get; set; } = "T-0001";

    public string Name { get; set; } = "Caja 1";

    public Guid BranchId { get; set; } = Guid.Empty;

    /// <summary>Archivo SQLite propio. Nunca en una carpeta de red.</summary>
    public string DatabasePath { get; set; } = "pos-agent.db";

    /// <summary>URL del servidor central.</summary>
    public string CentralUrl { get; set; } = "http://localhost:5122/";

    public int SyncIntervalSeconds { get; set; } = 5;

    public int BatchSize { get; set; } = 200;

    /// <summary>Solo loopback: la API local no se expone a la red.</summary>
    public string ListenUrl { get; set; } = "http://127.0.0.1:5199";

    /// <summary>Secreto compartido con Electron. Si falta, se genera y se guarda en disco.</summary>
    public string? Token { get; set; }

    /// <summary>Horas máximas operando sin sincronizar antes de bloquear ventas.</summary>
    public int MaxOfflineHours { get; set; } = 72;

    /// <summary>
    /// Siembra catálogo, usuarios y ajustes de demostración al arrancar. Solo para desarrollo y
    /// pruebas: una instalación real se configura con el asistente de primer arranque.
    /// </summary>
    public bool SeedDemoData { get; set; }

    /// <summary>Actualización automática de las tasas del BCV.</summary>
    public BcvOptions Bcv { get; set; } = new();

    /// <summary>Impresora térmica de esta caja.</summary>
    public Pos.Hardware.Printing.PrinterOptions Printer { get; set; } = new();

    /// <summary>Báscula de esta caja.</summary>
    public Pos.Hardware.Scale.ScaleOptions Scale { get; set; } = new();

    /// <summary>
    /// Probabilidad (0 a 1) de que una llamada al servidor falle. Solo para pruebas de caos:
    /// en producción debe quedar en 0.
    /// </summary>
    public double ChaosFailureRate { get; set; }

    /// <summary>Latencia artificial en milisegundos, para pruebas de caos.</summary>
    public int ChaosLatencyMs { get; set; }
}

/// <summary>
/// Lectura automática de las tasas oficiales. Si está desactivada, las tasas se cargan a mano.
/// </summary>
public sealed class BcvOptions
{
    public bool Enabled { get; set; } = true;

    /// <summary>Sitio oficial. Se lee el HTML porque el BCV no publica una API.</summary>
    public string Url { get; set; } = "https://www.bcv.org.ve/";

    /// <summary>Cada cuánto se consulta. El BCV publica una vez al día.</summary>
    public int IntervalMinutes { get; set; } = 60;

    public int TimeoutSeconds { get; set; } = 20;
}
