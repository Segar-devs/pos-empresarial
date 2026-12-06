using Pos.Contracts.Sync;

namespace Pos.LocalAgent.Sync;

public enum PushFailureKind
{
    None = 0,

    /// <summary>La terminal no está dada de alta en el servidor.</summary>
    TerminalNotRegistered = 1,

    /// <summary>El servidor espera una secuencia anterior: hay un hueco.</summary>
    SequenceGap = 2,

    /// <summary>No hubo respuesta: servidor caído, LAN cortada o timeout.</summary>
    Network = 3,

    /// <summary>El servidor respondió con error.</summary>
    Server = 4,

    /// <summary>
    /// La terminal reutilizó una secuencia con otra venta. Requiere reaprovisionar: no se
    /// recupera solo.
    /// </summary>
    SequenceCollision = 5,
}

public sealed record PushAttempt
{
    public required PushFailureKind Failure { get; init; }

    public SyncPushResult? Result { get; init; }

    public long? ExpectedSequence { get; init; }

    public string? Error { get; init; }

    public bool Succeeded => Failure == PushFailureKind.None;

    public static PushAttempt Ok(SyncPushResult result) => new()
    {
        Failure = PushFailureKind.None,
        Result = result,
    };

    public static PushAttempt NotRegistered() => new()
    {
        Failure = PushFailureKind.TerminalNotRegistered,
        Error = "terminal_no_registrada",
    };

    public static PushAttempt Gap(long? expectedSequence) => new()
    {
        Failure = PushFailureKind.SequenceGap,
        ExpectedSequence = expectedSequence,
        Error = $"hueco_de_secuencia (esperada {expectedSequence})",
    };

    public static PushAttempt Network(string error) => new()
    {
        Failure = PushFailureKind.Network,
        Error = error,
    };

    public static PushAttempt Server(string error) => new()
    {
        Failure = PushFailureKind.Server,
        Error = error,
    };

    public static PushAttempt Collision(long? sequence) => new()
    {
        Failure = PushFailureKind.SequenceCollision,
        ExpectedSequence = sequence,
        Error = $"secuencia_reutilizada ({sequence})",
    };
}

/// <summary>Cliente del servidor central. Interfaz propia para poder simular fallos en pruebas.</summary>
public interface ICentralApiClient
{
    Task<PushAttempt> PushAsync(SyncPushRequest request, CancellationToken cancellationToken);

    Task<bool> RegisterAsync(RegisterTerminalRequest request, CancellationToken cancellationToken);

    /// <summary>Sondeo de conectividad para cuando no hay eventos pendientes.</summary>
    Task<bool> PingAsync(CancellationToken cancellationToken);
}
