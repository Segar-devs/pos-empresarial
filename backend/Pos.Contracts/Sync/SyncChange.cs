using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pos.Contracts.Sync;

/// <summary>Un cambio publicado por el servidor para que la terminal lo aplique.</summary>
public sealed record SyncChange
{
    /// <summary>Cursor global del cambio.</summary>
    [JsonPropertyName("version")]
    public required long Version { get; init; }

    [JsonPropertyName("entityType")]
    public required string EntityType { get; init; }

    [JsonPropertyName("entityId")]
    public required string EntityId { get; init; }

    /// <summary><c>upsert</c> o <c>delete</c>.</summary>
    [JsonPropertyName("operation")]
    public required string Operation { get; init; }

    [JsonPropertyName("payload")]
    public required JsonElement Payload { get; init; }

    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }
}

/// <summary>Respuesta del pull: la página de cambios y el cursor para la siguiente.</summary>
public sealed record SyncPullResult
{
    [JsonPropertyName("nextCursor")]
    public required long NextCursor { get; init; }

    [JsonPropertyName("hasMore")]
    public required bool HasMore { get; init; }

    [JsonPropertyName("changes")]
    public required IReadOnlyList<SyncChange> Changes { get; init; }

    [JsonPropertyName("serverTime")]
    public required DateTimeOffset ServerTime { get; init; }
}

/// <summary>Alta de una terminal. En fase 0 se hace por API; luego será por código de emparejamiento.</summary>
public sealed record RegisterTerminalRequest
{
    [JsonPropertyName("terminalId")]
    public required string TerminalId { get; init; }

    [JsonPropertyName("name")]
    public required string Name { get; init; }

    [JsonPropertyName("branchId")]
    public required Guid BranchId { get; init; }
}

public sealed record RegisterTerminalResponse
{
    [JsonPropertyName("terminalId")]
    public required string TerminalId { get; init; }

    [JsonPropertyName("registeredAt")]
    public required DateTimeOffset RegisteredAt { get; init; }

    [JsonPropertyName("lastAppliedSequence")]
    public required long LastAppliedSequence { get; init; }
}
