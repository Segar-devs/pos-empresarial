using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Catalog;
using Pos.Domain.Common;
using Pos.Domain.Settings;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Catalog;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

/// <summary>Alta, edición e importación del catálogo. Solo Administrador y Supervisor.</summary>
[ApiController]
[Route("local/catalog")]
public sealed class CatalogAdminController(CatalogAdminService admin, CatalogService catalog) : ControllerBase
{
    /// <summary>Listado plano del catálogo para el panel de administración.</summary>
    [HttpGet("products")]
    public async Task<IActionResult> ListAsync(
        [FromQuery] bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        if (!IsManager())
        {
            return ManagerOnly();
        }

        return Ok(await admin.ListAsync(includeInactive, cancellationToken));
    }

    [HttpGet("taxes")]
    public async Task<IActionResult> TaxesAsync(CancellationToken cancellationToken)
        => Ok(await catalog.GetTaxesAsync(cancellationToken));

    [HttpPost("products")]
    public async Task<IActionResult> CreateAsync(
        [FromBody] ProductRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsManager())
        {
            return ManagerOnly();
        }

        try
        {
            var id = await admin.CreateAsync(ToInput(request), cancellationToken);
            return Created($"/local/catalog/products/{id}", new { productId = id });
        }
        catch (CatalogValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "catalogo_invalido", detail: ex.Message);
        }
    }

    [HttpPut("products/{productId:guid}")]
    public async Task<IActionResult> UpdateAsync(
        Guid productId,
        [FromBody] ProductRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsManager())
        {
            return ManagerOnly();
        }

        try
        {
            await admin.UpdateAsync(productId, ToInput(request), cancellationToken);
            return NoContent();
        }
        catch (CatalogValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "catalogo_invalido", detail: ex.Message);
        }
    }

    [HttpDelete("products/{productId:guid}")]
    public async Task<IActionResult> DeactivateAsync(Guid productId, CancellationToken cancellationToken)
    {
        if (!IsManager())
        {
            return ManagerOnly();
        }

        try
        {
            await admin.DeactivateAsync(productId, cancellationToken);
            return NoContent();
        }
        catch (CatalogValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "producto_inexistente", detail: ex.Message);
        }
    }

    /// <summary>Importa un CSV con encabezado. El cuerpo es el texto del archivo.</summary>
    [HttpPost("import")]
    public async Task<IActionResult> ImportAsync([FromBody] ImportRequest request, CancellationToken cancellationToken)
    {
        if (!IsManager())
        {
            return ManagerOnly();
        }

        try
        {
            return Ok(await admin.ImportAsync(request.Csv, cancellationToken));
        }
        catch (CatalogValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "csv_invalido", detail: ex.Message);
        }
    }

    private bool IsManager() =>
        HttpContext.Session()?.Role is UserRole.Owner or UserRole.Supervisor;

    private ObjectResult ManagerOnly() => Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "sin_permiso",
        detail: "Solo el administrador o un supervisor pueden modificar el catálogo.");

    private static ProductInput ToInput(ProductRequest request) => new(
        request.Name,
        request.CategoryId,
        request.TaxRateId,
        request.TracksStock,
        request.Variants
            .Select(x => new VariantInput(
                x.Id,
                x.Name,
                x.Sku,
                x.Barcode,
                x.PriceMinor,
                Enum.TryParse<Currency>(x.Currency, ignoreCase: true, out var currency) ? currency : Currency.VES,
                Enum.TryParse<PriceMode>(x.PriceMode, ignoreCase: true, out var mode) ? mode : PriceMode.FixedVes,
                x.ReferenceMinor,
                Enum.TryParse<SaleUnit>(x.SaleUnit, ignoreCase: true, out var unit) ? unit : SaleUnit.Unit))
            .ToList());
}

public sealed record ProductRequest(
    string Name,
    Guid? CategoryId,
    Guid? TaxRateId,
    bool TracksStock,
    IReadOnlyList<VariantRequest> Variants);

public sealed record VariantRequest(
    Guid? Id,
    string? Name,
    string? Sku,
    string? Barcode,
    long PriceMinor,
    string Currency,
    string? PriceMode = null,
    long ReferenceMinor = 0,
    string? SaleUnit = null);

public sealed record ImportRequest(string Csv);
