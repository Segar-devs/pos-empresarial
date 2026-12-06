using Microsoft.EntityFrameworkCore;
using Pos.Domain.Common;
using Pos.Domain.Payments;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Payments;

/// <summary>
/// Medios de pago de demostración. En producción llegarán del servidor central junto al
/// catálogo; aquí solo se siembran para poder cobrar desde el primer arranque.
/// </summary>
public static class PaymentMethodSeeder
{
    public static async Task SeedIfEmptyAsync(LocalDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.PaymentMethods.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        db.PaymentMethods.AddRange(
            Nuevo("cash_ves", "Efectivo Bs", PaymentKind.Cash, sortOrder: 1,
                affectsDrawer: true, requiresReference: false, OfflinePolicy.Allowed),

            Nuevo("pago_movil", "Pago Móvil", PaymentKind.Transfer, sortOrder: 2,
                affectsDrawer: false, requiresReference: true, OfflinePolicy.OnlineOnly),

            Nuevo("transferencia", "Transferencia", PaymentKind.Transfer, sortOrder: 3,
                affectsDrawer: false, requiresReference: true, OfflinePolicy.OnlineOnly),

            Nuevo("punto_venta", "Punto de venta", PaymentKind.Card, sortOrder: 4,
                affectsDrawer: false, requiresReference: false, OfflinePolicy.StoreAndForward),

            Nuevo("credito", "Crédito interno", PaymentKind.Credit, sortOrder: 5,
                affectsDrawer: false, requiresReference: false, OfflinePolicy.Allowed));

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static PaymentMethod Nuevo(
        string code,
        string name,
        PaymentKind kind,
        int sortOrder,
        bool affectsDrawer,
        bool requiresReference,
        OfflinePolicy offlinePolicy) => new()
        {
            Id = Guid.CreateVersion7(),
            Code = code,
            Name = name,
            Currency = Currency.VES,
            Kind = kind,
            AffectsDrawer = affectsDrawer,
            RequiresReference = requiresReference,
            OfflinePolicy = offlinePolicy,
            SortOrder = sortOrder,
        };
}
