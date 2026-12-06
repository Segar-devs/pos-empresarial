using Microsoft.AspNetCore.Mvc;
using Pos.Hardware.EscPos;
using Pos.Hardware.Printing;
using Pos.Infrastructure.Sqlite.Sales;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.LocalAgent.Controllers;

/// <summary>
/// Impresión térmica. Con `Agent:Printer:Kind=File` escribe el ticket a un archivo: sirve para
/// probar el flujo completo sin tener la impresora conectada.
/// </summary>
[ApiController]
[Route("local/print")]
public sealed class PrintController(
    PrinterService printer,
    TicketService tickets,
    SettingsService settings,
    AgentOptions options,
    TimeProvider clock) : ControllerBase
{
    [HttpGet]
    public IActionResult Get() => Ok(printer.Status());

    /// <summary>Ticket corto para ajustar el ancho, la letra y el cajón.</summary>
    [HttpPost("test")]
    public async Task<IActionResult> TestAsync(CancellationToken cancellationToken)
    {
        var business = await settings.GetEntityAsync(cancellationToken).ConfigureAwait(false);

        var payload = EscPosTicketEncoder.EncodeTest(
            business.Name,
            options.Name,
            clock.GetUtcNow(),
            printer.Width);

        return await SendAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    [HttpPost("ticket/{saleId:guid}")]
    public async Task<IActionResult> TicketAsync(Guid saleId, CancellationToken cancellationToken)
    {
        Domain.Sales.TicketDocument ticket;

        try
        {
            ticket = await tickets.BuildAsync(saleId, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "venta_inexistente", detail: ex.Message);
        }

        var payload = EscPosTicketEncoder.Encode(ticket, printer.Width);

        return await SendAsync(payload, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Cierre de turno en papel, con el arqueo y la firma.</summary>
    [HttpPost("shift/{sessionId:guid}")]
    public async Task<IActionResult> ShiftAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        Domain.Sales.ShiftCloseDocument document;

        try
        {
            document = await tickets.BuildShiftCloseAsync(sessionId, cancellationToken).ConfigureAwait(false);
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "turno_inexistente", detail: ex.Message);
        }

        return await SendAsync(EscPosTicketEncoder.EncodeShiftClose(document, printer.Width), cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Abre la gaveta sin imprimir. Sirve para dar vuelto o hacer cambio.</summary>
    [HttpPost("drawer")]
    public async Task<IActionResult> DrawerAsync(CancellationToken cancellationToken)
    {
        try
        {
            await printer.OpenDrawerAsync(cancellationToken).ConfigureAwait(false);

            return Ok(new { opened = true, target = printer.Target });
        }
        catch (InvalidOperationException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "sin_impresora", detail: ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "cajon_fallido", detail: ex.Message);
        }
    }

    private async Task<IActionResult> SendAsync(byte[] payload, CancellationToken cancellationToken)
    {
        try
        {
            var bytes = await printer.PrintAsync(payload, cancellationToken).ConfigureAwait(false);

            return Ok(new { sent = true, bytes, target = printer.Target });
        }
        catch (InvalidOperationException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "sin_impresora", detail: ex.Message);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Problem(statusCode: StatusCodes.Status502BadGateway, title: "impresion_fallida", detail: ex.Message);
        }
    }
}
