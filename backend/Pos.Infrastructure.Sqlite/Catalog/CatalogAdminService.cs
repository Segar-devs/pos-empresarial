using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Pricing;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.Infrastructure.Sqlite.Catalog;

public sealed record VariantInput(
    Guid? Id,
    string? Name,
    string? Sku,
    string? Barcode,
    long PriceMinor,
    Currency Currency,
    PriceMode PriceMode = PriceMode.FixedVes,
    long ReferenceMinor = 0,
    SaleUnit SaleUnit = SaleUnit.Unit);

public sealed record ProductInput(
    string Name,
    Guid? CategoryId,
    Guid? TaxRateId,
    bool TracksStock,
    IReadOnlyList<VariantInput> Variants);

public sealed record ImportResult(int Created, int Updated, int Skipped, IReadOnlyList<string> Errors);

public sealed record AdminProductRow(
    Guid ProductId,
    string Name,
    Guid? CategoryId,
    string? CategoryName,
    Guid TaxRateId,
    string TaxName,
    bool TracksStock,
    bool IsActive,
    Guid VariantId,
    string? VariantName,
    string? Sku,
    string? Barcode,
    long PriceMinor,
    string Currency,
    string PriceMode,
    long ReferenceMinor,
    string SaleUnit);

public sealed class CatalogValidationException(string message) : Exception(message);

/// <summary>
/// Alta, edición e importación del catálogo desde el panel del dueño.
/// </summary>
/// <remarks>
/// Las variantes que se quitan de un producto se <b>desactivan</b>, no se borran: una venta
/// histórica las referencia y el ticket debe seguir siendo legible.
/// </remarks>
public sealed class CatalogAdminService(LocalDbContext db, SettingsService settings)
{
    /// <summary>Listado plano para el panel: una fila por presentación.</summary>
    public async Task<IReadOnlyList<AdminProductRow>> ListAsync(
        bool includeInactive,
        CancellationToken cancellationToken)
    {
        var query =
            from variant in db.ProductVariants.AsNoTracking()
            join product in db.Products.AsNoTracking() on variant.ProductId equals product.Id
            join tax in db.TaxRates.AsNoTracking() on product.TaxRateId equals tax.Id
            join category in db.Categories.AsNoTracking() on product.CategoryId equals category.Id into categories
            from category in categories.DefaultIfEmpty()
            select new
            {
                variant,
                product,
                tax,
                CategoryName = category != null ? category.Name : null,
            };

        if (!includeInactive)
        {
            query = query.Where(x => x.variant.IsActive && x.product.IsActive);
        }

        var rows = await query
            .OrderBy(x => x.product.Name)
            .ThenBy(x => x.variant.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var rates = await settings.GetRatesAsync(cancellationToken).ConfigureAwait(false);
        var config = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        return rows
            .Select(x => new AdminProductRow(
                x.product.Id,
                x.product.Name,
                x.product.CategoryId,
                x.CategoryName,
                x.product.TaxRateId,
                x.tax.Name,
                x.product.TracksStock,
                x.product.IsActive && x.variant.IsActive,
                x.variant.Id,
                x.variant.Name,
                x.variant.Sku,
                x.variant.Barcode,
                PriceResolver.Resolve(x.variant, rates, config.RoundingMinor),
                x.variant.Currency.ToString(),
                x.variant.PriceMode.ToString(),
                x.variant.ReferenceMinor,
                x.variant.SaleUnit.ToString()))
            .ToList();
    }
    public async Task<Guid> CreateAsync(ProductInput input, CancellationToken cancellationToken)
    {
        await ValidateAsync(input, productId: null, cancellationToken).ConfigureAwait(false);

        var product = new Product
        {
            Id = Guid.CreateVersion7(),
            Name = input.Name.Trim(),
            CategoryId = input.CategoryId,
            TaxRateId = await ResolveTaxAsync(input.TaxRateId, cancellationToken).ConfigureAwait(false),
            TracksStock = input.TracksStock,
        };

        db.Products.Add(product);

        foreach (var variant in input.Variants)
        {
            db.ProductVariants.Add(ToVariant(product.Id, variant));
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return product.Id;
    }

    public async Task UpdateAsync(Guid productId, ProductInput input, CancellationToken cancellationToken)
    {
        var product = await db.Products
            .Include(x => x.Variants)
            .FirstOrDefaultAsync(x => x.Id == productId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new CatalogValidationException("El producto no existe.");

        await ValidateAsync(input, productId, cancellationToken).ConfigureAwait(false);

        product.Name = input.Name.Trim();
        product.CategoryId = input.CategoryId;
        product.TaxRateId = await ResolveTaxAsync(input.TaxRateId, cancellationToken).ConfigureAwait(false);
        product.TracksStock = input.TracksStock;

        var keep = input.Variants
            .Where(x => x.Id is not null)
            .Select(x => x.Id!.Value)
            .ToHashSet();

        foreach (var existing in product.Variants)
        {
            if (!keep.Contains(existing.Id))
            {
                existing.IsActive = false;
            }
        }

        foreach (var variant in input.Variants)
        {
            if (variant.Id is { } id)
            {
                var existing = product.Variants.FirstOrDefault(x => x.Id == id)
                    ?? throw new CatalogValidationException($"La variante {id} no pertenece al producto.");

                existing.Name = string.IsNullOrWhiteSpace(variant.Name) ? null : variant.Name.Trim();
                existing.Sku = NormalizeSku(variant.Sku);
                existing.Barcode = string.IsNullOrWhiteSpace(variant.Barcode) ? null : variant.Barcode.Trim();
                existing.PriceMinor = variant.PriceMinor;
                existing.PriceMode = variant.PriceMode;
                existing.ReferenceMinor = variant.ReferenceMinor;
                existing.Currency = variant.Currency;
                existing.SaleUnit = variant.SaleUnit;
                existing.IsActive = true;
            }
            else
            {
                db.ProductVariants.Add(ToVariant(product.Id, variant));
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Baja lógica: el producto deja de venderse pero el histórico se conserva.</summary>
    public async Task DeactivateAsync(Guid productId, CancellationToken cancellationToken)
    {
        var product = await db.Products
            .Include(x => x.Variants)
            .FirstOrDefaultAsync(x => x.Id == productId, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new CatalogValidationException("El producto no existe.");

        product.IsActive = false;

        foreach (var variant in product.Variants)
        {
            variant.IsActive = false;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Importa un CSV con encabezado:
    /// <c>sku,barcode,nombre,variante,categoria,impuesto,precio[,moneda][,unidad]</c>
    /// </summary>
    /// <remarks>
    /// <c>unidad</c> acepta <c>kg</c> para productos que se venden por peso; sin ella, por unidad.
    /// </remarks>
    public async Task<ImportResult> ImportAsync(string csv, CancellationToken cancellationToken)
    {
        var rows = ParseCsv(csv);

        if (rows.Count == 0)
        {
            throw new CatalogValidationException("El archivo no tiene filas.");
        }

        var header = rows[0].Select(x => x.Trim().ToLowerInvariant()).ToList();
        var required = new[] { "nombre", "precio" };

        foreach (var column in required)
        {
            if (!header.Contains(column))
            {
                throw new CatalogValidationException($"Falta la columna obligatoria '{column}'.");
            }
        }

        var taxes = await db.TaxRates.ToListAsync(cancellationToken).ConfigureAwait(false);
        var categories = await db.Categories.ToListAsync(cancellationToken).ConfigureAwait(false);
        var defaultTax = taxes.FirstOrDefault(x => x.IsDefault) ?? taxes.First();

        var created = 0;
        var updated = 0;
        var skipped = 0;
        var errors = new List<string>();

        for (var i = 1; i < rows.Count; i++)
        {
            var row = rows[i];

            if (row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            try
            {
                var sku = NormalizeSku(Field(row, header, "sku"));

                var name = Field(row, header, "nombre").Trim();
                var variantName = Field(row, header, "variante");
                var barcode = Field(row, header, "barcode");
                var categoryName = Field(row, header, "categoria");
                var taxName = Field(row, header, "impuesto");
                var currencyText = Field(row, header, "moneda");
                var unitText = Field(row, header, "unidad").Trim().ToLowerInvariant();
                var price = ParsePrice(Field(row, header, "precio"));

                var saleUnit = unitText is "kg" or "kilo" or "kilos" or "kilogramo" or "kilogramos"
                    ? SaleUnit.Kilogram
                    : SaleUnit.Unit;

                if (string.IsNullOrWhiteSpace(name))
                {
                    throw new CatalogValidationException("El nombre está vacío.");
                }

                var tax = string.IsNullOrWhiteSpace(taxName)
                    ? defaultTax
                    : taxes.FirstOrDefault(x => string.Equals(x.Name, taxName.Trim(), StringComparison.OrdinalIgnoreCase))
                      ?? throw new CatalogValidationException($"Impuesto desconocido: '{taxName}'.");

                var category = ResolveCategory(categoryName, categories);

                var currency = string.Equals(currencyText?.Trim(), "USD", StringComparison.OrdinalIgnoreCase)
                    ? Currency.USD
                    : Currency.VES;

                var variant = sku is null
                    ? null
                    : await db.ProductVariants
                        .FirstOrDefaultAsync(x => x.Sku == sku, cancellationToken)
                        .ConfigureAwait(false);

                if (variant is not null)
                {
                    var product = await db.Products
                        .FirstAsync(x => x.Id == variant.ProductId, cancellationToken)
                        .ConfigureAwait(false);

                    product.Name = name;
                    product.CategoryId = category?.Id;
                    product.TaxRateId = tax.Id;
                    product.IsActive = true;

                    variant.Name = string.IsNullOrWhiteSpace(variantName) ? null : variantName.Trim();
                    variant.Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim();
                    variant.PriceMinor = price;
                    variant.Currency = currency;
                    variant.SaleUnit = saleUnit;
                    variant.IsActive = true;

                    updated++;
                }
                else
                {
                    var product = new Product
                    {
                        Id = Guid.CreateVersion7(),
                        Name = name,
                        CategoryId = category?.Id,
                        TaxRateId = tax.Id,
                    };

                    db.Products.Add(product);

                    db.ProductVariants.Add(new ProductVariant
                    {
                        Id = Guid.CreateVersion7(),
                        ProductId = product.Id,
                        Name = string.IsNullOrWhiteSpace(variantName) ? null : variantName.Trim(),
                        Sku = sku,
                        Barcode = string.IsNullOrWhiteSpace(barcode) ? null : barcode.Trim(),
                        PriceMinor = price,
                        Currency = currency,
                        SaleUnit = saleUnit,
                    });

                    created++;
                }
            }
            catch (CatalogValidationException ex)
            {
                errors.Add($"Fila {i + 1}: {ex.Message}");
                skipped++;
            }
            catch (FormatException ex)
            {
                errors.Add($"Fila {i + 1}: {ex.Message}");
                skipped++;
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return new ImportResult(created, updated, skipped, errors);
    }

    private Category? ResolveCategory(string? name, List<Category> categories)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        var existing = categories.FirstOrDefault(x =>
            string.Equals(x.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            return existing;
        }

        var created = new Category
        {
            Id = Guid.CreateVersion7(),
            Name = trimmed,
            SortOrder = categories.Count + 1,
        };

        db.Categories.Add(created);
        categories.Add(created);

        return created;
    }

    /// <summary>
    /// Impuesto que se aplica cuando el alta no lo indica: el marcado como predeterminado en
    /// Ajustes. Todos los productos nuevos usan ese.
    /// </summary>
    private async Task<Guid> ResolveTaxAsync(Guid? provided, CancellationToken cancellationToken)
    {
        if (provided is { } taxRateId)
        {
            return taxRateId;
        }

        var defaultTax = await db.TaxRates
            .Where(x => x.IsDefault)
            .Select(x => (Guid?)x.Id)
            .FirstOrDefaultAsync(cancellationToken)
            .ConfigureAwait(false);

        return defaultTax
            ?? throw new CatalogValidationException(
                "No hay un IVA configurado. Configúralo en Ajustes antes de dar de alta productos.");
    }

    private async Task ValidateAsync(ProductInput input, Guid? productId, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(input.Name))
        {
            throw new CatalogValidationException("El nombre del producto es obligatorio.");
        }

        if (input.Variants.Count == 0)
        {
            throw new CatalogValidationException("El producto necesita al menos una presentación.");
        }

        if (input.TaxRateId is { } taxRateId &&
            !await db.TaxRates.AnyAsync(x => x.Id == taxRateId, cancellationToken).ConfigureAwait(false))
        {
            throw new CatalogValidationException("El impuesto indicado no existe.");
        }

        if (input.CategoryId is { } categoryId &&
            !await db.Categories.AnyAsync(x => x.Id == categoryId, cancellationToken).ConfigureAwait(false))
        {
            throw new CatalogValidationException("La categoría indicada no existe.");
        }

        foreach (var variant in input.Variants)
        {
            if (variant.PriceMinor < 0)
            {
                throw new CatalogValidationException("El precio no puede ser negativo.");
            }

            if (variant.PriceMode == PriceMode.FixedVes && variant.PriceMinor <= 0)
            {
                throw new CatalogValidationException("El precio debe ser mayor que cero.");
            }

            if (variant.PriceMode != PriceMode.FixedVes && variant.ReferenceMinor <= 0)
            {
                throw new CatalogValidationException("El precio de referencia debe ser mayor que cero.");
            }

            var sku = NormalizeSku(variant.Sku);

            if (sku is not null)
            {
                var duplicatedSku = await db.ProductVariants
                    .Where(x => x.Sku == sku && x.Id != (variant.Id ?? Guid.Empty))
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (duplicatedSku)
                {
                    throw new CatalogValidationException($"El SKU '{sku}' ya existe.");
                }
            }

            if (!string.IsNullOrWhiteSpace(variant.Barcode))
            {
                var barcode = variant.Barcode.Trim();

                var duplicatedBarcode = await db.ProductVariants
                    .Where(x => x.Barcode == barcode && x.Id != (variant.Id ?? Guid.Empty))
                    .AnyAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (duplicatedBarcode)
                {
                    throw new CatalogValidationException($"El código de barras '{barcode}' ya existe.");
                }
            }
        }
    }

    private static ProductVariant ToVariant(Guid productId, VariantInput variant) => new()
    {
        Id = Guid.CreateVersion7(),
        ProductId = productId,
        Name = string.IsNullOrWhiteSpace(variant.Name) ? null : variant.Name.Trim(),
        Sku = NormalizeSku(variant.Sku),
        Barcode = string.IsNullOrWhiteSpace(variant.Barcode) ? null : variant.Barcode.Trim(),
        PriceMinor = variant.PriceMinor,
        PriceMode = variant.PriceMode,
        ReferenceMinor = variant.ReferenceMinor,
        Currency = variant.Currency,
        SaleUnit = variant.SaleUnit,
    };

    private static string Field(List<string> row, List<string> header, string column)
    {
        var index = header.IndexOf(column);

        return index >= 0 && index < row.Count ? row[index] : string.Empty;
    }

    /// <summary>SKU vacío es "sin SKU". Se guarda nulo para que varios productos puedan no tenerlo.</summary>
    private static string? NormalizeSku(string? sku) =>
        string.IsNullOrWhiteSpace(sku) ? null : sku.Trim();

    /// <summary>Acepta "1.250,50" y "1250.50". El separador decimal es el último que aparece.</summary>
    private static long ParsePrice(string value)
    {
        var clean = value.Trim().Replace(" ", string.Empty).Replace("$", string.Empty).Replace("Bs", string.Empty);

        if (clean.Length == 0)
        {
            throw new FormatException("El precio está vacío.");
        }

        var lastComma = clean.LastIndexOf(',');
        var lastDot = clean.LastIndexOf('.');

        if (lastComma > lastDot)
        {
            // Formato es-VE: coma decimal, punto de miles.
            clean = clean.Replace(".", string.Empty).Replace(',', '.');
        }
        else
        {
            // Formato en-US: coma de miles.
            clean = clean.Replace(",", string.Empty);
        }

        if (!decimal.TryParse(clean, NumberStyles.Number, CultureInfo.InvariantCulture, out var number))
        {
            throw new FormatException($"Precio inválido: '{value}'.");
        }

        return (long)decimal.Round(number * 100m, 0, MidpointRounding.AwayFromZero);
    }

    /// <summary>Parser CSV mínimo con soporte de comillas dobles.</summary>
    private static List<List<string>> ParseCsv(string csv)
    {
        var rows = new List<List<string>>();
        var current = new List<string>();
        var field = new StringBuilder();
        var quoted = false;

        for (var i = 0; i < csv.Length; i++)
        {
            var c = csv[i];

            if (quoted)
            {
                if (c == '"')
                {
                    if (i + 1 < csv.Length && csv[i + 1] == '"')
                    {
                        field.Append('"');
                        i++;
                    }
                    else
                    {
                        quoted = false;
                    }
                }
                else
                {
                    field.Append(c);
                }

                continue;
            }

            switch (c)
            {
                case '"':
                    quoted = true;
                    break;
                case ',':
                    current.Add(field.ToString());
                    field.Clear();
                    break;
                case '\r':
                    break;
                case '\n':
                    current.Add(field.ToString());
                    field.Clear();
                    rows.Add(current);
                    current = [];
                    break;
                default:
                    field.Append(c);
                    break;
            }
        }

        if (field.Length > 0 || current.Count > 0)
        {
            current.Add(field.ToString());
            rows.Add(current);
        }

        return rows;
    }
}
