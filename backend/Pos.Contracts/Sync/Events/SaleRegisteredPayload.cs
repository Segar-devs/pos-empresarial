using System.Text.Json.Serialization;

namespace Pos.Contracts.Sync.Events;

/// <summary>Cuerpo del evento <c>SaleRegistered</c>, versión 2 (incluye pagos).</summary>
/// <remarks>
/// Los importes viajan como entero en unidades mínimas más la moneda, nunca como número
/// decimal: así no hay pérdida al pasar por JSON y el servidor puede sumar sin ambigüedad.
/// </remarks>
public sealed record SaleRegisteredPayload
{
    [JsonPropertyName("saleId")]
    public required Guid SaleId { get; init; }

    [JsonPropertyName("terminalId")]
    public required string TerminalId { get; init; }

    [JsonPropertyName("totalMinor")]
    public required long TotalMinor { get; init; }

    [JsonPropertyName("currency")]
    public required string Currency { get; init; }

    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("cashierName")]
    public string? CashierName { get; init; }

    [JsonPropertyName("payments")]
    public IReadOnlyList<SalePaymentPayload> Payments { get; init; } = [];
}

public sealed record SalePaymentPayload
{
    [JsonPropertyName("methodCode")]
    public required string MethodCode { get; init; }

    [JsonPropertyName("methodName")]
    public required string MethodName { get; init; }

    [JsonPropertyName("amountMinor")]
    public required long AmountMinor { get; init; }

    [JsonPropertyName("changeMinor")]
    public required long ChangeMinor { get; init; }

    [JsonPropertyName("currency")]
    public required string Currency { get; init; }

    [JsonPropertyName("reference")]
    public string? Reference { get; init; }
}

public static class SyncEventTypes
{
    public const string SaleRegistered = "SaleRegistered";

    /// <summary>Devolución total o parcial de una venta anterior.</summary>
    public const string SaleReturned = "SaleReturned";

    /// <summary>
    /// Sustituye a un evento cuyo payload no se pudo serializar. Conserva la posición en la
    /// secuencia para no dejar un hueco y deja constancia para conciliación.
    /// </summary>
    public const string EventCorrupted = "EventCorrupted";
}

/// <summary>Cuerpo del evento <c>SaleReturned</c>, versión 1.</summary>
public sealed record SaleReturnedPayload
{
    [JsonPropertyName("returnSaleId")]
    public required Guid ReturnSaleId { get; init; }

    [JsonPropertyName("originalSaleId")]
    public required Guid OriginalSaleId { get; init; }

    [JsonPropertyName("terminalId")]
    public required string TerminalId { get; init; }

    [JsonPropertyName("totalMinor")]
    public required long TotalMinor { get; init; }

    [JsonPropertyName("currency")]
    public required string Currency { get; init; }

    [JsonPropertyName("createdAt")]
    public required DateTimeOffset CreatedAt { get; init; }

    [JsonPropertyName("cashierName")]
    public string? CashierName { get; init; }

    [JsonPropertyName("reason")]
    public string? Reason { get; init; }

    [JsonPropertyName("payments")]
    public IReadOnlyList<SalePaymentPayload> Payments { get; init; } = [];

    [JsonPropertyName("lines")]
    public IReadOnlyList<SaleReturnedLinePayload> Lines { get; init; } = [];
}

public sealed record SaleReturnedLinePayload
{
    [JsonPropertyName("originalSaleLineId")]
    public Guid? OriginalSaleLineId { get; init; }

    [JsonPropertyName("description")]
    public required string Description { get; init; }

    [JsonPropertyName("quantityMilli")]
    public required long QuantityMilli { get; init; }

    [JsonPropertyName("totalMinor")]
    public required long TotalMinor { get; init; }
}
