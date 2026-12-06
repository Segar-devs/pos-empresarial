using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Users;
using Pos.LocalAgent.Auth;

namespace Pos.LocalAgent.Controllers;

/// <summary>Usuarios de la caja. Solo Administrador y Supervisor.</summary>
[ApiController]
[Route("local/users")]
public sealed class UsersController(UsersService users) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> ListAsync(
        [FromQuery] bool includeInactive = false,
        CancellationToken cancellationToken = default)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        return Ok(await users.ListAsync(includeInactive, cancellationToken));
    }

    [HttpPost]
    public async Task<IActionResult> CreateAsync(
        [FromBody] CreateUserRequest request,
        CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        if (!Enum.TryParse<UserRole>(request.Role, ignoreCase: true, out var role))
        {
            return ValidationProblem($"Rol no soportado: '{request.Role}'.");
        }

        try
        {
            var id = await users.CreateAsync(request.Name, role, request.Pin, cancellationToken);
            return Created($"/local/users/{id}", new { userId = id });
        }
        catch (UserValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "usuario_invalido", detail: ex.Message);
        }
    }

    [HttpPut("{id:guid}")]
    public async Task<IActionResult> UpdateAsync(
        Guid id,
        [FromBody] UpdateUserRequest request,
        CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        if (!Enum.TryParse<UserRole>(request.Role, ignoreCase: true, out var role))
        {
            return ValidationProblem($"Rol no soportado: '{request.Role}'.");
        }

        try
        {
            await users.UpdateAsync(id, request.Name, role, request.Pin, cancellationToken);
            return NoContent();
        }
        catch (UserValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status400BadRequest, title: "usuario_invalido", detail: ex.Message);
        }
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> DeactivateAsync(Guid id, CancellationToken cancellationToken)
    {
        if (!HttpContext.IsManager())
        {
            return SinPermiso();
        }

        var current = HttpContext.Session();

        if (current is null)
        {
            return SinPermiso();
        }

        try
        {
            await users.DeactivateAsync(id, current.UserId, cancellationToken);
            return NoContent();
        }
        catch (UserValidationException ex)
        {
            return Problem(statusCode: StatusCodes.Status409Conflict, title: "usuario_no_eliminable", detail: ex.Message);
        }
    }

    private ObjectResult SinPermiso() => Problem(
        statusCode: StatusCodes.Status403Forbidden,
        title: "sin_permiso",
        detail: "Solo el administrador o un supervisor pueden gestionar usuarios.");
}

public sealed record CreateUserRequest(string Name, string Role, string Pin);

public sealed record UpdateUserRequest(string Name, string Role, string? Pin);
