namespace Pos.Infrastructure.Postgres.Persistence.Entities;

/// <summary>
/// Flujo de cambios del servidor hacia las terminales (lado <c>pull</c> de la sincronización).
/// </summary>
/// <remarks>
/// Cada cambio de catálogo, precio, impuesto, cliente, cupo o tasa recibe un
/// <see cref="Version"/> monotónico. La terminal guarda su último cursor y pide "dame lo que sea
/// mayor que esto". Nunca se reutiliza una versión, ni siquiera al borrar.
/// </remarks>
public sealed class ChangeLogEntry
{
    /// <summary>Cursor global, monotonico y creciente.</summary>
    public long Version { get; set; }

    /// <summary><c>product</c>, <c>price</c>, <c>tax</c>, <c>customer</c>, <c>quota</c>, <c>rate</c>…</summary>
    public required string EntityType { get; set; }

    public required string EntityId { get; set; }

    /// <summary><c>upsert</c> o <c>delete</c>.</summary>
    public required string Operation { get; set; }

    /// <summary>Estado completo de la entidad, para que la terminal no tenga que pedirla aparte.</summary>
    public required string Payload { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
}
