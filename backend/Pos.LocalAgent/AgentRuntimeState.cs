namespace Pos.LocalAgent;

/// <summary>Estado en memoria que la interfaz necesita para mostrar si hay conexión.</summary>
public sealed class AgentRuntimeState
{
    public DateTimeOffset? LastSuccessfulSyncAt { get; set; }

    public DateTimeOffset? LastAttemptAt { get; set; }

    /// <summary>Momento en que se detectó la caída. Se limpia al primer contacto exitoso.</summary>
    public DateTimeOffset? OfflineSince { get; set; }

    public string? LastError { get; set; }

    /// <summary>Requiere intervención humana: la terminal debe reaprovisionarse.</summary>
    public bool RequiresAttention { get; set; }

    /// <summary>
    /// En línea solo si el último contacto con el servidor fue exitoso. El sincronizador
    /// sondea aunque no haya eventos pendientes, para que el indicador no mienta.
    /// </summary>
    public bool IsOnline => OfflineSince is null && LastSuccessfulSyncAt is not null;

    /// <summary>Horas acumuladas sin contacto, base para los umbrales de 24/48/72 h.</summary>
    public double OfflineHours =>
        OfflineSince is null ? 0 : (DateTimeOffset.UtcNow - OfflineSince.Value).TotalHours;
}
