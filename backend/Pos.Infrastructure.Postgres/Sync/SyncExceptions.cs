namespace Pos.Infrastructure.Postgres.Sync;

/// <summary>La terminal envió una secuencia que el servidor no conoce.</summary>
public sealed class TerminalNotRegisteredException(string terminalId)
    : Exception($"La terminal '{terminalId}' no está registrada.")
{
    public string TerminalId { get; } = terminalId;
}

/// <summary>
/// Hay un hueco en la secuencia: falta un evento anterior. El servidor no aplica lo que viene
/// después para no construir un estado incoherente.
/// </summary>
public sealed class SequenceGapException(long expectedSequence, long receivedSequence)
    : Exception($"Se esperaba la secuencia {expectedSequence} y llegó {receivedSequence}.")
{
    public long ExpectedSequence { get; } = expectedSequence;

    public long ReceivedSequence { get; } = receivedSequence;
}

/// <summary>El cursor del pull es anterior a lo que el servidor conserva.</summary>
public sealed class CursorExpiredException(long firstAvailableVersion)
    : Exception("El cursor es demasiado antiguo. Se requiere una instantánea completa.")
{
    public long FirstAvailableVersion { get; } = firstAvailableVersion;
}

/// <summary>
/// La terminal reutilizó una secuencia ya aplicada con otro evento.
/// </summary>
/// <remarks>
/// Ocurre cuando se reinstala o se borra la base local sin reiniciar la identidad de la
/// terminal. No es un reenvío: es una venta distinta ocupando un número ya usado. Aceptarla
/// silenciosamente haría desaparecer la venta nueva, así que se rechaza el lote y se exige
/// reaprovisionar la terminal.
/// </remarks>
public sealed class SequenceCollisionException(long sequence, Guid existingEventId)
    : Exception($"La secuencia {sequence} ya fue usada por el evento {existingEventId}.")
{
    public long Sequence { get; } = sequence;

    public Guid ExistingEventId { get; } = existingEventId;
}
