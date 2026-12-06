using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pos.Contracts.Sync;

/// <summary>
/// Sobre común de todo evento que viaja de una terminal al servidor central.
/// </summary>
/// <remarks>
/// <para>
/// El orden entre terminales lo da <see cref="Sequence"/>, nunca <see cref="OccurredAtLocal"/>:
/// los relojes de las cajas no son confiables.
/// </para>
/// <para>
/// <see cref="EventId"/> es un UUIDv7 (ordenable por tiempo) y junto con
/// (<see cref="TerminalId"/>, <see cref="Sequence"/>) forma la doble clave de idempotencia.
/// </para>
/// </remarks>
public sealed record SyncEventEnvelope
{
    /// <summary>UUIDv7 generado por la terminal. Clave de idempotencia.</summary>
    [JsonPropertyName("eventId")]
    public required Guid EventId { get; init; }

    /// <summary>Identificador de la terminal de origen.</summary>
    [JsonPropertyName("terminalId")]
    public required string TerminalId { get; init; }

    /// <summary>Secuencia monotónica por terminal, sin huecos.</summary>
    [JsonPropertyName("sequence")]
    public required long Sequence { get; init; }

    /// <summary>Tipo de evento, p. ej. <c>SaleRegistered</c>.</summary>
    [JsonPropertyName("type")]
    public required string Type { get; init; }

    /// <summary>Identificador del agregado afectado.</summary>
    [JsonPropertyName("aggregateId")]
    public required string AggregateId { get; init; }

    /// <summary>Versión del contrato del <see cref="Payload"/>.</summary>
    [JsonPropertyName("schemaVersion")]
    public required int SchemaVersion { get; init; }

    /// <summary>Hora local de la terminal. Informativa, no ordena.</summary>
    [JsonPropertyName("occurredAtLocal")]
    public required DateTimeOffset OccurredAtLocal { get; init; }

    /// <summary>Hora de recepción. La pone el servidor.</summary>
    [JsonPropertyName("occurredAtServer")]
    public DateTimeOffset? OccurredAtServer { get; init; }

    /// <summary>Cuerpo específico del tipo de evento.</summary>
    [JsonPropertyName("payload")]
    public required JsonElement Payload { get; init; }
}

/// <summary>Lote de eventos enviado por la terminal.</summary>
public sealed record SyncPushRequest
{
    [JsonPropertyName("terminalId")]
    public required string TerminalId { get; init; }

    [JsonPropertyName("fromSequence")]
    public required long FromSequence { get; init; }

    [JsonPropertyName("events")]
    public required IReadOnlyList<SyncEventEnvelope> Events { get; init; }
}

/// <summary>Resultado del push: qué se confirmó y qué quedó observado.</summary>
public sealed record SyncPushResult
{
    [JsonPropertyName("ackedThrough")]
    public required long AckedThrough { get; init; }

    [JsonPropertyName("rejected")]
    public IReadOnlyList<SyncRejection> Rejected { get; init; } = [];

    /// <summary>Hora del servidor, para que la terminal corrija su reloj.</summary>
    [JsonPropertyName("serverTime")]
    public required DateTimeOffset ServerTime { get; init; }

    /// <summary>Desfase medido entre reloj de terminal y servidor.</summary>
    [JsonPropertyName("clockDriftSeconds")]
    public required int ClockDriftSeconds { get; init; }
}

/// <summary>
/// Evento aceptado como hecho pero observado: la venta ya se cobró y no se rechaza.
/// </summary>
public sealed record SyncRejection
{
    [JsonPropertyName("sequence")]
    public required long Sequence { get; init; }

    [JsonPropertyName("reason")]
    public required string Reason { get; init; }

    [JsonPropertyName("exceptionId")]
    public string? ExceptionId { get; init; }
}
