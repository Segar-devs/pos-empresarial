namespace Pos.LocalAgent.Auth;

/// <summary>
/// Exige una sesión de usuario en toda la API local salvo el estado y el propio login.
/// </summary>
/// <remarks>
/// Es la diferencia entre autenticar la máquina (token del agente) y autenticar a la persona.
/// Sin esto, cualquiera que se siente frente a la caja puede cobrar y no hay auditoría. Las únicas
/// rutas abiertas son las que no tienen a nadie detrás: estado, login, primer arranque y la
/// pantalla del cliente (solo lectura).
/// </remarks>
public sealed class SessionMiddleware(RequestDelegate next)
{
    public const string ItemKey = "agent_session";

    public async Task InvokeAsync(HttpContext context, SessionStore sessions)
    {
        var path = context.Request.Path;

        if (path.StartsWithSegments("/local/health")
            || path.StartsWithSegments("/local/auth")
            || path.StartsWithSegments("/local/setup")
            || path.StartsWithSegments("/local/display"))
        {
            await next(context);
            return;
        }

        var session = sessions.Validate(context.Request.Headers["X-Session-Token"].ToString());

        if (session is null)
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { error = "sesion_requerida" });
            return;
        }

        context.Items[ItemKey] = session;

        await next(context);
    }
}
