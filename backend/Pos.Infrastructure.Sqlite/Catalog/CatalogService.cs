using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Pricing;
using Pos.Infrastructure.Sqlite.Persistence;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.Infrastructure.Sqlite.Catalog;

public sealed record CatalogItem(
    Guid VariantId,
    Guid ProductId,
    string Name,
    string? VariantName,
    string? Sku,
    string? Barcode,
    long PriceMinor,
    Currency Currency,
    int TaxRateBp,
    string TaxName,
    Guid? CategoryId,
    string? CategoryName,
    string SaleUnit = "Unit");

public sealed record CatalogCategory(Guid Id, string Name);

public sealed record TaxRateView(Guid Id, string Name, int RateBp, bool IsDefault);

/// <summary>Búsqueda del catálogo local del agente.</summary>
public sealed class CatalogService(LocalDbContext db, SettingsService settings)
{
    public async Task<IReadOnlyList<CatalogCategory>> GetCategoriesAsync(CancellationToken cancellationToken)
        => await db.Categories
            .Where(x => x.IsActive)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .Select(x => new CatalogCategory(x.Id, x.Name))
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

    /// <summary>Tasas disponibles para el formulario de producto.</summary>
    public async Task<IReadOnlyList<TaxRateView>> GetTaxesAsync(CancellationToken cancellationToken)
    {
        // La tasa se guarda como entero; la conversión a puntos base se hace en memoria porque
        // multiplicar decimales no se traduce a SQL en SQLite.
        var taxes = await db.TaxRates
            .AsNoTracking()
            .OrderByDescending(x => x.IsDefault)
            .ThenBy(x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return taxes
            .Select(x => new TaxRateView(
                x.Id,
                x.Name,
                (int)decimal.Round(x.Rate * 10_000m, 0, MidpointRounding.AwayFromZero),
                x.IsDefault))
            .ToList();
    }

    /// <summary>
    /// Busca por nombre, variante, SKU o código de barras.
    /// </summary>
    /// <remarks>
    /// El filtro se hace en memoria sobre el catálogo local, no en SQL, para poder ignorar
    /// tildes: un cajero escribe "cafe" y debe encontrar "Café molido". Un catálogo de terminal
    /// son cientos o pocos miles de filas; el coste es despreciable frente a la corrección.
    /// </remarks>
    public async Task<IReadOnlyList<CatalogItem>> SearchAsync(
        string? search,
        Guid? categoryId,
        int limit,
        CancellationToken cancellationToken)
    {
        limit = Math.Clamp(limit, 1, 200);

        var query =
            from variant in db.ProductVariants
            join product in db.Products on variant.ProductId equals product.Id
            join tax in db.TaxRates on product.TaxRateId equals tax.Id
            join category in db.Categories on product.CategoryId equals category.Id into categories
            from category in categories.DefaultIfEmpty()
            where variant.IsActive && product.IsActive
            select new
            {
                variant,
                product,
                tax,
                CategoryId = product.CategoryId,
                CategoryName = category != null ? category.Name : null,
            };

        if (categoryId is not null)
        {
            query = query.Where(x => x.CategoryId == categoryId);
        }

        var rows = await query
            .OrderBy(x => x.product.Name)
            .ThenBy(x => x.variant.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        var rates = await settings.GetRatesAsync(cancellationToken).ConfigureAwait(false);
        var config = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        var items = rows
            .Select(row => new CatalogItem(
                row.variant.Id,
                row.product.Id,
                row.product.Name,
                row.variant.Name,
                row.variant.Sku,
                row.variant.Barcode,
                PriceResolver.Resolve(row.variant, rates, config.RoundingMinor),
                row.variant.Currency,
                (int)decimal.Round(row.tax.Rate * 10_000m, 0, MidpointRounding.AwayFromZero),
                row.tax.Name,
                row.CategoryId,
                row.CategoryName,
                row.variant.SaleUnit.ToString()))
            .ToList();

        if (string.IsNullOrWhiteSpace(search))
        {
            return items.Take(limit).ToList();
        }

        var term = Normalize(search);

        return items
            .Select(item => new
            {
                Item = item,
                Match = Normalize($"{item.Name} {item.VariantName} {item.Sku} {item.Barcode}"),
                Exact = Normalize(item.Sku) == term || Normalize(item.Barcode ?? string.Empty) == term,
            })
            .Where(x => x.Match.Contains(term, StringComparison.Ordinal))
            .OrderByDescending(x => x.Exact)
            .ThenBy(x => x.Item.Name)
            .Take(limit)
            .Select(x => x.Item)
            .ToList();
    }

    /// <summary>Quita tildes y diéresis para comparar. "Café" y "cafe" deben encontrarse.</summary>
    private static string Normalize(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var decomposed = value.Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);

        foreach (var character in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(character) != UnicodeCategory.NonSpacingMark)
            {
                builder.Append(char.ToLowerInvariant(character));
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
