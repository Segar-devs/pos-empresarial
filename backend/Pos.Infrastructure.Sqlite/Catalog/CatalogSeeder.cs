using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Catalog;

/// <summary>
/// Catálogo de demostración para poder operar la pantalla de venta desde el primer arranque.
/// </summary>
/// <remarks>
/// Solo se ejecuta si la terminal no tiene productos. En producción el catálogo llega por el
/// <c>ChangeLog</c> desde el servidor central; esto es el equivalente al <em>seed</em> de
/// desarrollo, no un mecanismo de sincronización.
/// </remarks>
public static class CatalogSeeder
{
    public static async Task SeedIfEmptyAsync(LocalDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Products.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        var iva = await TaxRateSeeder
            .EnsureAsync(db, "IVA 16 %", 0.16m, isDefault: true, cancellationToken)
            .ConfigureAwait(false);

        var exento = await TaxRateSeeder
            .EnsureAsync(db, "Exento", 0m, isDefault: false, cancellationToken)
            .ConfigureAwait(false);

        var bebidas = NuevaCategoria("Bebidas", 1);
        var panaderia = NuevaCategoria("Panadería", 2);
        var charcuteria = NuevaCategoria("Charcutería", 3);
        var limpieza = NuevaCategoria("Limpieza", 4);
        var snacks = NuevaCategoria("Snacks", 5);
        var textil = NuevaCategoria("Textil", 6);

        // Los impuestos los crea TaxRateSeeder/EnsureAsync; aquí solo se reutilizan.
        db.Categories.AddRange(bebidas, panaderia, charcuteria, limpieza, snacks, textil); var productos = new List<(Product Product, ProductVariant Variant)>
        {
            Crear("Agua mineral 600 ml", bebidas.Id, iva.Id, "AGU-600", 1200, "7591234500019"),
            Crear("Refresco cola 2 L", bebidas.Id, iva.Id, "REF-2L", 4500, "7591234500026"),
            Crear("Café molido 250 g", bebidas.Id, iva.Id, "CAF-250", 7850, "7591234500033"),
            Crear("Jugo de naranja 1 L", bebidas.Id, iva.Id, "JUG-1L", 3200, "7591234500040"),
            Crear("Pan campesino", panaderia.Id, exento.Id, "PAN-CAM", 3500, "7591234500057"),
            Crear("Croissant de mantequilla", panaderia.Id, iva.Id, "PAN-CRO", 1800, "7591234500064"),
            Crear("Torta de chocolate", panaderia.Id, iva.Id, "TOR-CHO", 12000, "7591234500071"),
            Crear("Queso blanco duro 1 kg", charcuteria.Id, exento.Id, "QUE-1KG", 16500, "7591234500088"),
            Crear("Jamón ahumado 250 g", charcuteria.Id, iva.Id, "JAM-250", 9200, "7591234500095"),
            Crear("Jabón de baño", limpieza.Id, iva.Id, "JAB-BAN", 2800, "7591234500101"),
            Crear("Detergente 1 kg", limpieza.Id, iva.Id, "DET-1KG", 6400, "7591234500118"),
            Crear("Papas fritas 45 g", snacks.Id, iva.Id, "PAP-45G", 4500, "7591234500125"),
            Crear("Chocolate 80 g", snacks.Id, iva.Id, "CHO-80G", 2200, "7591234500132"),
            Crear("Galletas de soda", snacks.Id, iva.Id, "GAL-SOD", 1550, "7591234500149"),
        };

        // Producto con variantes: una sola entidad, tres presentaciones.
        var camiseta = new Product
        {
            Id = Guid.CreateVersion7(),
            Name = "Camiseta básica",
            CategoryId = textil.Id,
            TaxRateId = iva.Id,
        };

        productos.Add((camiseta, NuevaVariante(camiseta.Id, "Talla S", "CAM-S", 8900, null)));
        productos.Add((camiseta, NuevaVariante(camiseta.Id, "Talla M", "CAM-M", 8900, null)));
        productos.Add((camiseta, NuevaVariante(camiseta.Id, "Talla L", "CAM-L", 8900, null)));

        foreach (var (product, variant) in productos)
        {
            // Se añaden por separado: un hijo nuevo con clave ya asignada, descubierto solo por
            // la navegación, se marcaría como Modified en lugar de Added.
            if (!db.Products.Local.Any(x => x.Id == product.Id))
            {
                db.Products.Add(product);
            }

            db.ProductVariants.Add(variant);
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static Category NuevaCategoria(string name, int sortOrder) => new()
    {
        Id = Guid.CreateVersion7(),
        Name = name,
        SortOrder = sortOrder,
    };

    private static (Product, ProductVariant) Crear(
        string name,
        Guid categoryId,
        Guid taxRateId,
        string sku,
        long priceMinor,
        string? barcode)
    {
        var product = new Product
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            CategoryId = categoryId,
            TaxRateId = taxRateId,
        };

        return (product, NuevaVariante(product.Id, null, sku, priceMinor, barcode));
    }

    private static ProductVariant NuevaVariante(
        Guid productId,
        string? name,
        string sku,
        long priceMinor,
        string? barcode) => new()
        {
            Id = Guid.CreateVersion7(),
            ProductId = productId,
            Name = name,
            Sku = sku,
            Barcode = barcode,
            PriceMinor = priceMinor,
            Currency = Currency.VES,
        };
}
