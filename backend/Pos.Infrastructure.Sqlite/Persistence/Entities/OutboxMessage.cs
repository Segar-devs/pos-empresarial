namespace Pos.Infrastructure.Sqlite.Persistence.Entities;

/// <summary>
/// Evento pendiente de sincronizar. Se escribe en la <b>misma transacción</b> que la venta:
/// si la transacción falla, no existe ni la venta ni el evento.
/// </summary>
public sealed class OutboxMessage
{
    /// <summary>UUIDv7 generado en la terminal. Clave de idempotencia.</summary>
    public Guid EventId { get; set; }

    /// <summary>Secuencia monotónica de esta terminal, sin huecos.</summary>
    public long Sequence { get; set; }

    public required string Type { get; set; }

    public required string AggregateId { get; set; }

    public int SchemaVersion { get; set; }

    public required string Payload { get; set; }

    public DateTimeOffset OccurredAtLocal { get; set; }

    public OutboxStatus Status { get; set; } = OutboxStatus.Pending;

    public int Attempts { get; set; }

    public DateTimeOffset? NextAttemptAt { get; set; }

    public string? LastError { get; set; }
}

public enum OutboxStatus
{
    Pending = 0,
    Sent = 1,

    /// <summary>Fallo de negocio: no se reintenta, se marca para revisión humana.</summary>
    Failed = 2,
}
