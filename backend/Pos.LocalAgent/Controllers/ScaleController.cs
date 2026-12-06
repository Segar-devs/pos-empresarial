using Microsoft.AspNetCore.Mvc;
using Pos.Hardware.Scale;

namespace Pos.LocalAgent.Controllers;

/// <summary>
/// Lectura del peso. Con `Agent:Scale:Kind=Simulated` el peso se fija por API, así se puede probar
/// la venta por kilo sin conectar una báscula.
/// </summary>
[ApiController]
[Route("local/scale")]
public sealed class ScaleController(ScaleService scale) : ControllerBase
{
    [HttpGet]
    public IActionResult Get()
        => Ok(new { enabled = scale.Enabled, kind = scale.Kind, target = scale.Target });

    [HttpGet("weight")]
    public async Task<IActionResult> WeightAsync(CancellationToken cancellationToken)
    {
        try
        {
            return Ok(new { grams = await scale.ReadAsync(cancellationToken).ConfigureAwait(false) });
        }
        catch (ScaleException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "bascula", detail: ex.Message);
        }
    }

    [HttpPost("simulate")]
    public IActionResult Simulate([FromBody] SimulateScaleRequest request)
    {
        try
        {
            scale.Simulate(request.Grams);

            return NoContent();
        }
        catch (ScaleException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "bascula_simulada", detail: ex.Message);
        }
    }
}

public sealed record SimulateScaleRequest(long Grams);
