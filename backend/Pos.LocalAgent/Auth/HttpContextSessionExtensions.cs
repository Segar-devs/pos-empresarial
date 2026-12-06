using Pos.Domain.Sales;
using Pos.Domain.Users;

namespace Pos.LocalAgent.Auth;

public static class HttpContextSessionExtensions
{
    public static AgentSession? Session(this HttpContext context) =>
        context.Items[SessionMiddleware.ItemKey] as AgentSession;

    public static bool IsManager(this HttpContext context) =>
        context.Session()?.Role is UserRole.Owner or UserRole.Supervisor;

    /// <summary>Quien opera sale de la sesión, nunca de lo que envíe el cliente.</summary>
    public static CashierRef Cashier(this HttpContext context) =>
        context.Session() is { } session
            ? new CashierRef(session.UserId, session.Name)
            : new CashierRef(null, null);
}
