using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Cash;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

/// <summary>
/// Devoluciones de una venta. Solo administrador y supervisor: es dinero que sale de la gaveta.
/// </summary>
[ApiController]
[Route("local/sales")]
public sealed class ReturnsController(ReturnService returns, AgentOptions options) : ControllerBase
{
    [HttpPost("{saleId:guid}/returns")]
    public async Task<IActionResult> ReturnAsync(
        Guid saleId,
        [FromBody] ReturnRequest request,
        CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "sin_permiso",
                detail: "Solo el administrador o un supervisor pueden registrar devoluciones.");
        }

        var lines = request.Lines?
            .Select(x => new ReturnRequestLine(x.SaleLineId, x.QuantityMilli))
            .ToList() ?? [];

        try
        {
            var sale = await returns
                .ReturnAsync(
                    options.TerminalId,
                    saleId,
                    HttpContext.Cashier(),
                    request.PaymentMethodId,
                    lines,
                    request.Reason,
                    cancellationToken)
                .ConfigureAwait(false);

            return Created(
                $"/local/sales/{sale.Id}",
                new
                {
                    saleId = sale.Id,
                    originalSaleId = sale.OriginalSaleId,
                    totalMinor = sale.TotalMinor,
                    currency = sale.TotalCurrency.ToString(),
                    createdAt = sale.CreatedAt,
                    kind = sale.Kind.ToString(),
                });
        }
        catch (ReturnNotAllowedException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "devolucion_no_permitida", detail: ex.Message);
        }
        catch (ReturnQuantityException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "cantidad_invalida", detail: ex.Message);
        }
        catch (NoOpenShiftException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "sin_turno", detail: ex.Message);
        }
    }
}

public sealed record ReturnRequest(
    IReadOnlyList<ReturnLineRequest>? Lines,
    string? Reason,
    Guid? PaymentMethodId);

public sealed record ReturnLineRequest(Guid SaleLineId, long QuantityMilli);
