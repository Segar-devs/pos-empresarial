using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Reports;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

[ApiController]
[Route("local/reports")]
public sealed class ReportsController(ReportService reports) : ControllerBase
{
    /// <summary>Resumen del día. Solo Administrador y Supervisor.</summary>
    [HttpGet("day")]
    public async Task<IActionResult> DayAsync(
        [FromQuery] DateOnly? date,
        CancellationToken cancellationToken)
    {
        if (HttpContext.Session()?.Role is not (UserRole.Owner or UserRole.Supervisor))
        {
            return Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "sin_permiso",
                detail: "Solo el administrador o un supervisor pueden ver los reportes.");
        }

        var dia = date ?? DateOnly.FromDateTime(DateTime.Now);

        return Ok(await reports.DayAsync(dia, cancellationToken));
    }

    /// <summary>Resumen del turno, para el cierre de caja.</summary>
    [HttpGet("shift/{sessionId:guid}")]
    public async Task<IActionResult> ShiftAsync(Guid sessionId, CancellationToken cancellationToken)
    {
        try
        {
            return Ok(await reports.ShiftAsync(sessionId, cancellationToken));
        }
        catch (KeyNotFoundException ex)
        {
            return Problem(statusCode: StatusCodes.Status404NotFound, title: "turno_inexistente", detail: ex.Message);
        }
    }
}
