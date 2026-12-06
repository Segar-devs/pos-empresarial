using Microsoft.AspNetCore.Mvc;
using Pos.Hardware.EscPos;
using Pos.Infrastructure.Sqlite.Sales;

namespace Pos.LocalAgent.Controllers;

[ApiController]
[Route("local/sales")]
public sealed class TicketController(TicketService tickets) : ControllerBase
{
    /// <summary>Documento del ticket para previsualizar o imprimir desde la interfaz.</summary>
    [HttpGet("{saleId:guid}/ticket")]
    public async Task<IActionResult> GetAsync(Guid saleId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await tickets.BuildAsync(saleId, cancellationToken));
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "venta_inexistente", detail: ex.Message);
        }
    }

    /// <summary>
    /// Ticket en comandos ESC/POS, listo para enviar al puerto de la impresora.
    /// </summary>
    [HttpGet("{saleId:guid}/ticket/escpos")]
    public async Task<IActionResult> EscPosAsync(
        Guid saleId,
        [FromQuery] int width = 42,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var ticket = await tickets.BuildAsync(saleId, cancellationToken);
            var bytes = EscPosTicketEncoder.Encode(ticket, Math.Clamp(width, 32, 48));

            return File(bytes, "application/octet-stream", $"ticket-{saleId:N}.bin");
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "venta_inexistente", detail: ex.Message);
        }
    }
}
