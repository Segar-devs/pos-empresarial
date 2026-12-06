namespace Pos.Infrastructure.Sqlite.Persistence.Entities;

/// <summary>
/// Último intento de actualizar las tasas desde el BCV. Fila única.
/// </summary>
/// <remarks>
/// Se guarda en disco a propósito: si el proceso se reinicia, el administrador tiene que poder ver
/// cuándo se actualizaron las tasas por última vez y por qué falló el último intento. Eso no puede
/// vivir solo en memoria.
/// </remarks>
public sealed class RateSyncRecord
{
    public const int SingletonId = 1;

    public int Id { get; init; } = SingletonId;

    public DateTimeOffset? LastAttemptAt { get; set; }

    public DateTimeOffset? LastSuccessAt { get; set; }

    public string? LastError { get; set; }

    /// <summary>De dónde se leyó: `BCV`.</summary>
    public string Source { get; set; } = "BCV";
}
