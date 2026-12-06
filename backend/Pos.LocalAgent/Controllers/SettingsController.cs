using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Settings;
using Pos.Infrastructure.Sqlite.Rates;
using Pos.Infrastructure.Sqlite.Settings;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

/// <summary>Datos del negocio y tasas BCV. Solo Administrador y Supervisor.</summary>
[ApiController]
[Route("local/settings")]
public sealed class SettingsController(SettingsService settings, RateSyncService rates) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetAsync(CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        return Ok(await ViewAsync(cancellationToken));
    }

    [HttpPut]
    public async Task<IActionResult> UpdateAsync(
        [FromBody] SettingsRequest request,
        CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        try
        {
            await settings.UpdateAsync(
                new SettingsInput(
                    request.Name,
                    request.TaxId,
                    request.Address,
                    request.Phone,
                    request.PricesIncludeTax,
                    request.RoundingMinor,
                    request.TicketFooter,
                    request.DisplayCurrency,
                    request.CartCurrency,
                    request.TaxRatePercent),
                cancellationToken);

            return Ok(await ViewAsync(cancellationToken));
        }
        catch (SettingsValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "ajustes_invalidos", detail: ex.Message);
        }
    }

    [HttpPut("rates")]
    public async Task<IActionResult> SetRateAsync(
        [FromBody] RateRequest request,
        CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        if (!Enum.TryParse<RateSource>(request.Source, ignoreCase: true, out var source))
        {
            return ValidationProblem($"Tasa no soportada: '{request.Source}'.");
        }

        try
        {
            await settings.SetRateAsync(source, request.Rate, cancellationToken);

            return Ok(await ViewAsync(cancellationToken));
        }
        catch (SettingsValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "tasa_invalida", detail: ex.Message);
        }
    }

    /// <summary>
    /// Fuerza una consulta al BCV ahora mismo. Es lo que usa el botón "Actualizar ahora" y lo que
    /// el asistente dispara al terminar la instalación.
    /// </summary>
    [HttpPost("rates/sync")]
    public async Task<IActionResult> SyncRatesAsync(CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        var result = await rates.SyncAsync(cancellationToken);

        if (result.Error is not null)
        {
            // 200 con el error adentro: la caja no tiene que tratar esto como una caída del POS.
            return Ok(new
            {
                settings = await ViewAsync(cancellationToken),
                changed = false,
                error = result.Error,
            });
        }

        return Ok(new
        {
            settings = await ViewAsync(cancellationToken),
            changed = result.Changed,
            usd = result.Usd,
            eur = result.Eur,
            validityDate = result.ValidityDate,
            error = (string?)null,
        });
    }

    private async Task<SettingsView> ViewAsync(CancellationToken cancellationToken)
    {
        var view = await settings.GetAsync(cancellationToken);

        return view with { RateSync = await rates.StatusAsync(cancellationToken) };
    }

    private ObjectResult SinPermiso() => Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "sin_permiso",
        detail: "Solo el administrador o un supervisor pueden cambiar los ajustes.");
}

public sealed record SettingsRequest(
    string Name,
    string? TaxId,
    string? Address,
    string? Phone,
    bool PricesIncludeTax,
    int RoundingMinor,
    string? TicketFooter,
    DisplayCurrency DisplayCurrency = DisplayCurrency.Both,
    DisplayCurrency CartCurrency = DisplayCurrency.Both,
    decimal TaxRatePercent = 16m);

public sealed record RateRequest(string Source, decimal Rate);
