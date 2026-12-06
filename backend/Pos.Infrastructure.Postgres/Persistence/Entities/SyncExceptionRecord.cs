namespace Pos.Infrastructure.Postgres.Persistence.Entities;

/// <summary>
/// Anomalía detectada al aplicar un evento. Nunca significa "venta rechazada": la venta ya
/// ocurrió y el cliente ya pagó. Significa "esto hay que conciliarlo".
/// </summary>
public sealed class SyncExceptionRecord
{
    public Guid Id { get; set; }

    public required string TerminalId { get; set; }

    public long Sequence { get; set; }

    /// <summary><c>over_quota</c>, <c>stale_rate</c>, <c>price_out_of_band</c>, <c>stock_discrepancy</c>…</summary>
    public required string Reason { get; set; }

    /// <summary><c>info</c>, <c>warning</c>, <c>critical</c>.</summary>
    public required string Severity { get; set; }

    public string? Detail { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    /// <summary><c>pending</c>, <c>adjusted</c>, <c>accepted</c>.</summary>
    public string Resolution { get; set; } = "pending";

    public string? ResolvedBy { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }
}
