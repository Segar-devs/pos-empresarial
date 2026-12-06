using Pos.Domain.Common;

namespace Pos.Domain.Payments;

public enum PaymentKind
{
    Cash = 0,
    Card = 1,
    Transfer = 2,
    Wallet = 3,
    Credit = 4,
}

/// <summary>Qué puede hacer un medio de pago cuando no hay conexión.</summary>
public enum OfflinePolicy
{
    /// <summary>Se cobra sin red: efectivo.</summary>
    Allowed = 0,

    /// <summary>Se cobra sin red con límite y confirmación posterior.</summary>
    StoreAndForward = 1,

    /// <summary>Requiere confirmación del proveedor: no se puede cobrar sin red.</summary>
    OnlineOnly = 2,
}

/// <summary>
/// Medio de pago configurable. Es un dato, no un <c>enum</c>: en Venezuela aparecen métodos
/// nuevos (Pago Móvil, Zelle, USDT) y añadirlos no debe requerir recompilar.
/// </summary>
public sealed class PaymentMethod
{
    public Guid Id { get; init; }

    /// <summary>Código estable para integraciones: <c>cash_ves</c>, <c>pago_movil</c>.</summary>
    public required string Code { get; init; }

    public required string Name { get; init; }

    public Currency Currency { get; init; }

    public PaymentKind Kind { get; init; }

    /// <summary>Entra al arqueo físico de caja.</summary>
    public bool AffectsDrawer { get; init; }

    /// <summary>Exige número de referencia o comprobante.</summary>
    public bool RequiresReference { get; init; }

    public OfflinePolicy OfflinePolicy { get; init; }

    public int SortOrder { get; init; }

    public bool IsActive { get; init; } = true;
}
