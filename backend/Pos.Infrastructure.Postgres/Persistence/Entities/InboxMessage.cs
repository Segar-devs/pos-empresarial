namespace Pos.Infrastructure.Postgres.Persistence.Entities;

/// <summary>
/// Registro de un evento recibido de una terminal.
/// </summary>
/// <remarks>
/// Es la pieza de idempotencia del servidor: las claves únicas
/// (<see cref="TerminalId"/> + <see cref="Sequence"/>) y <see cref="EventId"/> hacen que
/// reenviar el mismo lote cien veces no cree nada.
/// </remarks>
public sealed class InboxMessage
{
    public Guid Id { get; set; }

    public required string TerminalId { get; set; }

    /// <summary>Secuencia monotónica por terminal. Junto con TerminalId es clave única.</summary>
    public long Sequence { get; set; }

    public Guid EventId { get; set; }

    public required string Type { get; set; }

    public required string AggregateId { get; set; }

    public int SchemaVersion { get; set; }

    /// <summary>Hora del reloj de la terminal. Informativa: no ordena nada.</summary>
    public DateTimeOffset OccurredAtLocal { get; set; }

    /// <summary>Hora de recepción en el servidor.</summary>
    public DateTimeOffset ReceivedAt { get; set; }

    public required string Payload { get; set; }

    public InboxStatus Status { get; set; }
}

public enum InboxStatus
{
    /// <summary>Aplicado sin observaciones.</summary>
    Applied = 0,

    /// <summary>Aceptado como hecho, pero con anomalía conciliable.</summary>
    Observed = 1,

    /// <summary>No se pudo aplicar. La secuencia avanza para no bloquear la cola.</summary>
    Failed = 2,
}
