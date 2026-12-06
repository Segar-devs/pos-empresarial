using Microsoft.AspNetCore.Mvc;
using Pos.Domain.Users;

namespace Pos.LocalAgent.Auth;

[ApiController]
[Route("local/auth")]
public sealed class AuthController(AuthService auth, SessionStore sessions) : ControllerBase
{
    /// <summary>Usuarios activos de la caja. No expone PIN ni hash.</summary>
    [HttpGet("users")]
    public async Task<IActionResult> UsersAsync(CancellationToken cancellationToken)
        => Ok(await auth.ListUsersAsync(cancellationToken));

    [HttpPost("login")]
    [ProducesResponseType<LoginResponse>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status429TooManyRequests)]
    public async Task<IActionResult> LoginAsync(
        [FromBody] LoginRequest request,
        CancellationToken cancellationToken)
    {
        if (!PinHasher.IsValidPin(request.Pin))
        {
            return Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "pin_invalido",
                detail: "El PIN debe tener entre 4 y 8 dígitos.");
        }

        var outcome = await auth.LoginAsync(request.UserId, request.Pin, cancellationToken);

        if (!outcome.Success)
        {
            var status = outcome.Error == "bloqueado"
                ? StatusCodes.Status429TooManyRequests
                : StatusCodes.Status401Unauthorized;

            return Problem(statusCode: status, title: outcome.Error, detail: Mensaje(outcome.Error));
        }

        var session = outcome.Session!;

        return Ok(new LoginResponse(
            session.Token,
            new UserView(session.UserId, session.Name, session.Role.ToString()),
            session.ExpiresAt));
    }

    [HttpPost("logout")]
    public IActionResult Logout()
    {
        sessions.Logout(Request.Headers["X-Session-Token"].ToString());
        return NoContent();
    }

    /// <summary>Sesión actual, para que el cliente sepa si sigue vigente.</summary>
    [HttpGet("me")]
    public IActionResult Me()
    {
        var session = sessions.Validate(Request.Headers["X-Session-Token"].ToString());

        return session is null
            ? Unauthorized()
            : Ok(new UserView(session.UserId, session.Name, session.Role.ToString()));
    }

    private static string Mensaje(string? error) => error switch
    {
        "bloqueado" => "Demasiados intentos. Espera un minuto.",
        "usuario_no_encontrado" => "Ese usuario no existe en esta caja.",
        _ => "PIN incorrecto.",
    };
}

public sealed record LoginRequest(Guid UserId, string Pin);

public sealed record LoginResponse(string Token, UserView User, DateTimeOffset ExpiresAt);
