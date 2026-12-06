using Pos.Domain.Common;

namespace Pos.Domain.Sales;

/// <summary>
/// Pago aplicado a una venta. Guarda el nombre del método en el momento del cobro para que un
/// cambio posterior en la configuración no altere tickets históricos.
/// </summary>
public sealed class SalePayment
{
    public Guid Id { get; init; }

    public Guid SaleId { get; init; }

    public Guid PaymentMethodId { get; init; }

    public required string MethodCode { get; init; }

    public required string MethodName { get; init; }

    public long AmountMinor { get; init; }

    /// <summary>Vuelto entregado. Solo tiene sentido en efectivo.</summary>
    public long ChangeMinor { get; init; }

    public Currency Currency { get; init; }

    public string? Reference { get; init; }
}

/// <summary>Intención de pago validada por el carrito, antes de crear la venta.</summary>
public sealed record PaymentIntent(
    Guid MethodId,
    string MethodCode,
    string MethodName,
    long AmountMinor,
    long ChangeMinor,
    Currency Currency,
    string? Reference,
    bool AffectsDrawer = false);
