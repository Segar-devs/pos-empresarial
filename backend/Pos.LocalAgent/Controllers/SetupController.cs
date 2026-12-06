using Microsoft.AspNetCore.Mvc;
using Pos.Infrastructure.Sqlite.Settings;

namespace Pos.LocalAgent.Controllers;

/// <summary>
/// Asistente de primer arranque. Se ejecuta antes de cualquier login, por eso no exige sesión.
/// </summary>
[ApiController]
[Route("local/setup")]
public sealed class SetupController(SetupService setup) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> StatusAsync(CancellationToken cancellationToken)
        => Ok(await setup.StatusAsync(cancellationToken));

    [HttpPost]
    public async Task<IActionResult> CompleteAsync(
        [FromBody] SetupRequest request,
        CancellationToken cancellationToken)
    {
        try
        {
            var userId = await setup.CompleteAsync(
                new SetupInput(
                    request.BusinessName,
                    request.TaxId,
                    request.AdminName,
                    request.AdminPin,
                    request.BcvUsd,
                    request.BcvEur,
                    request.PricesIncludeTax,
                    request.Phone,
                    request.Address),
                cancellationToken);

            return Ok(new { completed = true, userId });
        }
        catch (SetupAlreadyCompletedException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "configuracion_completa", detail: ex.Message);
        }
        catch (SettingsValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "configuracion_invalida", detail: ex.Message);
        }
    }
}

public sealed record SetupRequest(
    string BusinessName,
    string? TaxId,
    string AdminName,
    string AdminPin,
    decimal? BcvUsd,
    decimal? BcvEur,
    bool PricesIncludeTax,
    string? Phone = null,
    string? Address = null);
