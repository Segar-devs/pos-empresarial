using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Pos.Contracts.Sync;
using Pos.Infrastructure.Postgres.Persistence;
using Pos.Infrastructure.Postgres.Persistence.Entities;

namespace Pos.Api.Controllers;

/// <summary>
/// Registro de terminales. En fase 0 es una llamada autenticada por API key; el flujo real de
/// aprovisionamiento usará un código de emparejamiento de un solo uso.
/// </summary>
[ApiController]
[Route("api/terminals")]
public sealed class TerminalsController(CentralDbContext db, TimeProvider clock) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<RegisterTerminalResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<RegisterTerminalResponse>(StatusCodes.Status201Created)]
    public async Task<ActionResult<RegisterTerminalResponse>> RegisterAsync(
        [FromBody] RegisterTerminalRequest request,
        CancellationToken cancellationToken)
    {
        var existing = await db.Terminals
            .FirstOrDefaultAsync(x => x.TerminalId == request.TerminalId, cancellationToken);

        if (existing is not null)
        {
            return Ok(Map(existing));
        }

        var terminal = new TerminalRecord
        {
            TerminalId = request.TerminalId,
            Name = request.Name,
            BranchId = request.BranchId,
            RegisteredAt = clock.GetUtcNow(),
            LastAppliedSequence = 0,
            IsActive = true,
        };

        db.Terminals.Add(terminal);
        await db.SaveChangesAsync(cancellationToken);

        return Created($"/api/terminals/{terminal.TerminalId}", Map(terminal));
    }

    [HttpGet("{terminalId}")]
    public async Task<ActionResult<RegisterTerminalResponse>> GetAsync(
        string terminalId,
        CancellationToken cancellationToken)
    {
        var terminal = await db.Terminals
            .FirstOrDefaultAsync(x => x.TerminalId == terminalId, cancellationToken);

        return terminal is null ? NotFound() : Ok(Map(terminal));
    }

    private static RegisterTerminalResponse Map(TerminalRecord terminal) => new()
    {
        TerminalId = terminal.TerminalId,
        RegisteredAt = terminal.RegisteredAt,
        LastAppliedSequence = terminal.LastAppliedSequence,
    };
}
