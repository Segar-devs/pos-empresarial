using Microsoft.AspNetCore.Mvc;
using Pos.Contracts.Sync;
using Pos.Infrastructure.Postgres.Sync;

namespace Pos.Api.Controllers;

/// <summary>
/// Protocolo de sincronización entre POS Agent y servidor central.
/// </summary>
[ApiController]
[Route("api/sync")]
public sealed class SyncController(SyncPushService push, SyncPullService pull) : ControllerBase
{
    /// <summary>Envía un lote de eventos. Idempotente: reenviar no duplica.</summary>
    [HttpPost("push")]
    [ProducesResponseType<SyncPushResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<ActionResult<SyncPushResult>> PushAsync(
        [FromBody] SyncPushRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await push.PushAsync(request, cancellationToken));
        }
        catch (TerminalNotRegisteredException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "terminal_no_registrada",
                detail: ex.Message,
                extensions: new Dictionary<string, object?> { ["terminalId"] = ex.TerminalId });
        }
        catch (SequenceGapException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "hueco_de_secuencia",
                detail: ex.Message,
                extensions: new Dictionary<string, object?>
                {
                    ["expectedSequence"] = ex.ExpectedSequence,
                    ["receivedSequence"] = ex.ReceivedSequence,
                });
        }
        catch (SequenceCollisionException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "secuencia_reutilizada",
                detail: ex.Message,
                extensions: new Dictionary<string, object?>
                {
                    ["sequence"] = ex.Sequence,
                    ["existingEventId"] = ex.ExistingEventId,
                });
        }
    }

    /// <summary>Devuelve los cambios maestros posteriores al cursor de la terminal.</summary>
    [HttpGet("pull")]
    [ProducesResponseType<SyncPullResult>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status410Gone)]
    public async Task<ActionResult<SyncPullResult>> PullAsync(
        [FromQuery] long cursor = 0,
        [FromQuery] int limit = 200,
        CancellationToken cancellationToken = default)
    {
        try
        {
            return Ok(await pull.PullAsync(cursor, limit, cancellationToken));
        }
        catch (CursorExpiredException ex)
        {
            return Problem(
                statusCode: StatusCodes.Status410Gone,
                title: "cursor_expirado",
                detail: ex.Message,
                extensions: new Dictionary<string, object?> { ["firstAvailableVersion"] = ex.FirstAvailableVersion });
        }
    }
}
