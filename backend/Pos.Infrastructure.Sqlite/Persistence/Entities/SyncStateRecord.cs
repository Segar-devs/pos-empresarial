namespace Pos.Infrastructure.Sqlite.Persistence.Entities;

/// <summary>Estado de sincronización de esta terminal. Fila única con <c>Id = 1</c>.</summary>
public sealed class SyncStateRecord
{
    public const int SingletonId = 1;

    public int Id { get; set; } = SingletonId;

    /// <summary>Última secuencia que el servidor confirmó.</summary>
    public long LastAckedSequence { get; set; }

    /// <summary>Último cursor del <c>ChangeLog</c> del servidor aplicado localmente.</summary>
    public long LastPulledVersion { get; set; }

    public DateTimeOffset? LastSyncAt { get; set; }

    /// <summary>Desfase medido contra el reloj del servidor en el último push.</summary>
    public int ClockDriftSeconds { get; set; }
}
