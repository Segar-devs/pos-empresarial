using System.Security.Cryptography;
using System.Text;

namespace Pos.LocalAgent.Security;

/// <summary>
/// Exige un token compartido en cada llamada a la API local.
/// </summary>
/// <remarks>
/// <para>
/// Escuchar en loopback no es suficiente: cualquier proceso del equipo —incluido un renderer
/// comprometido— puede llamar a <c>127.0.0.1</c>. El token vive en disco con permisos del
/// usuario y solo lo conoce el proceso principal de Electron.
/// </para>
/// <para>
/// <c>/local/health</c> queda abierto para que el instalador y el soporte puedan diagnosticar
/// sin credenciales. No expone datos de negocio.
/// </para>
/// </remarks>
public sealed class AgentTokenMiddleware(RequestDelegate next, AgentOptions options)
{
    private readonly byte[] _expected = Encoding.UTF8.GetBytes(options.Token ?? string.Empty);

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/local/health"))
        {
            await next(context);
            return;
        }

        if (_expected.Length == 0 ||
            !context.Request.Headers.TryGetValue("X-Agent-Token", out var provided))
        {
            await RechazarAsync(context);
            return;
        }

        var candidate = Encoding.UTF8.GetBytes(provided.ToString());

        if (candidate.Length != _expected.Length ||
            !CryptographicOperations.FixedTimeEquals(candidate, _expected))
        {
            await RechazarAsync(context);
            return;
        }

        await next(context);
    }

    private static async Task RechazarAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(new { error = "token_invalido" });
    }
}
