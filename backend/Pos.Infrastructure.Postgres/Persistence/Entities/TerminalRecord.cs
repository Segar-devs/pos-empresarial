namespace Pos.Infrastructure.Postgres.Persistence.Entities;

/// <summary>Terminal registrada en el servidor central.</summary>
public sealed class TerminalRecord
{
    /// <summary>Identificador legible, p. ej. <c>T-0007</c>.</summary>
    public required string TerminalId { get; set; }

    public required string Name { get; set; }

    public Guid BranchId { get; set; }

    /// <summary>
    /// Última secuencia aplicada. Si llega un push que empieza más adelante, hay un hueco y
    /// el servidor responde 409 para que la terminal reenvíe lo que falta.
    /// </summary>
    public long LastAppliedSequence { get; set; }

    public DateTimeOffset RegisteredAt { get; set; }

    public DateTimeOffset? LastSeenAt { get; set; }

    /// <summary>Desfase medido en el último push. Sirve para detectar relojes mal configurados.</summary>
    public int LastClockDriftSeconds { get; set; }

    public bool IsActive { get; set; } = true;
}
