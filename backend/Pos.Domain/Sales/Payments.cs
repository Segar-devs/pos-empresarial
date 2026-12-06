namespace Pos.Domain.Sales;

/// <summary>Quién está cobrando. El nombre se congela en la venta para los reportes históricos.</summary>
public sealed record CashierRef(Guid? Id, string? Name);

/// <summary>Pago tal como lo envía el cliente, antes de validarlo.</summary>
public sealed record PaymentRequest(Guid MethodId, long AmountMinor, string? Reference);
public sealed class PaymentRequiredException()
    : Exception("La venta necesita al menos un medio de pago.");

public sealed class PaymentMethodNotFoundException(Guid methodId)
    : Exception($"El medio de pago {methodId} no existe o está inactivo.")
{
    public Guid MethodId { get; } = methodId;
}

public sealed class InsufficientPaymentException(long requiredMinor, long paidMinor)
    : Exception($"Faltan {(requiredMinor - paidMinor) / 100m:0.00} para cubrir la venta.")
{
    public long RequiredMinor { get; } = requiredMinor;

    public long PaidMinor { get; } = paidMinor;
}

public sealed class ChangeRequiresCashException()
    : Exception("Para dar vuelto, al menos un pago debe ser en efectivo.");
