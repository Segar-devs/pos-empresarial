using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Cash;
using Pos.Domain.Common;
using Pos.Infrastructure.Sqlite.Cash;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

/// <summary>Turno de caja: apertura con fondo, retiros, entradas y cierre con arqueo.</summary>
[ApiController]
[Route("local/cash")]
public sealed class CashController(CashService cash, AgentOptions options) : ControllerBase
{
    /// <summary>Turno abierto o, si no hay, el último cerrado.</summary>
    [HttpGet]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        var session = await cash.GetLatestAsync(options.TerminalId, cancellationToken);
        return Ok(session is null ? null : ToView(session));
    }

    [HttpPost("open")]
    public async Task<IActionResult> OpenAsync(
        [FromBody] OpenShiftRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var session = await cash
                .OpenAsync(options.TerminalId, HttpContext.Cashier(), request.OpeningFloatMinor, cancellationToken)
                .ConfigureAwait(false);

            return Ok(ToView(session));
        }
        catch (ShiftAlreadyOpenException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "turno_ya_abierto", detail: ex.Message);
        }
        catch (CashAmountInvalidException ex)
        {
            return ValidationProblem(ex.Message);
        }
    }

    [HttpPost("movements")]
    public async Task<IActionResult> MovementAsync(
        [FromBody] MovementRequest request,
        CancellationToken cancellationToken)
    {
        if (!Enum.TryParse<CashMovementKind>(request.Kind, ignoreCase: true, out var kind))
        {
            return ValidationProblem($"Tipo de movimiento no soportado: '{request.Kind}'.");
        }

        try
        {
            var session = await cash
                .RegisterMovementAsync(options.TerminalId, HttpContext.Cashier(), kind, request.AmountMinor, request.Reason, cancellationToken)
                .ConfigureAwait(false);

            return Ok(ToView(session));
        }
        catch (NoOpenShiftException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "sin_turno", detail: ex.Message);
        }
        catch (CashAmountInvalidException ex)
        {
            return ValidationProblem(ex.Message);
        }
        catch (ArgumentOutOfRangeException ex)
        {
            return ValidationProblem(ex.Message);
        }
    }

    [HttpPost("close")]
    public async Task<IActionResult> CloseAsync(
        [FromBody] CloseShiftRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var session = await cash
                .CloseAsync(options.TerminalId, HttpContext.Cashier(), request.CountedMinor, request.Notes, cancellationToken)
                .ConfigureAwait(false);

            return Ok(ToView(session));
        }
        catch (ShiftNotOpenException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "sin_turno", detail: ex.Message);
        }
        catch (CashAmountInvalidException ex)
        {
            return ValidationProblem(ex.Message);
        }
    }

    private static ShiftView ToView(CashSession session) => new(
        session.Id,
        session.Status.ToString(),
        session.OpenedByName,
        session.OpenedAt,
        session.ClosedAt,
        session.OpeningFloatMinor,
        session.CashSalesMinor,
        session.WithdrawalsMinor,
        session.DepositsMinor,
        session.ExpectedCashMinor,
        session.CountedMinor,
        session.DifferenceMinor,
        session.Currency.ToString(),
        session.CashReturnsMinor,
        session.ClosedByName,
        session.Notes);
}

public sealed record OpenShiftRequest(long OpeningFloatMinor);

public sealed record MovementRequest(string Kind, long AmountMinor, string? Reason);

public sealed record CloseShiftRequest(long CountedMinor, string? Notes);

public sealed record ShiftView(
    Guid SessionId,
    string Status,
    string OpenedByName,
    DateTimeOffset OpenedAt,
    DateTimeOffset? ClosedAt,
    long OpeningFloatMinor,
    long CashSalesMinor,
    long WithdrawalsMinor,
    long DepositsMinor,
    long ExpectedCashMinor,
    long? CountedMinor,
    long? DifferenceMinor,
    string Currency,
    long CashReturnsMinor = 0,
    string? ClosedByName = null,
    string? Notes = null);
