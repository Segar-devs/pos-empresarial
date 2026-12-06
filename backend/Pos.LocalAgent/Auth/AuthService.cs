using System.Collections.Concurrent;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.LocalAgent.Auth;

/// <summary>Sesión de una persona en esta caja. Vive en memoria del agente.</summary>
public sealed class AgentSession
{
    public required string Token { get; init; }

    public required Guid UserId { get; init; }

    public required string Name { get; init; }

    public required UserRole Role { get; init; }

    public DateTimeOffset ExpiresAt { get; set; }

    public DateTimeOffset LastSeenAt { get; set; }
}

/// <summary>
/// Sesiones activas y control de intentos fallidos.
/// </summary>
/// <remarks>
/// Singleton y en memoria: una sesión de caja no debe sobrevivir a un reinicio del agente, y
/// guardarla en disco añadiría un secreto que no aporta nada.
/// </remarks>
public sealed class SessionStore(TimeProvider clock)
{
    private static readonly TimeSpan SessionLength = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LockoutLength = TimeSpan.FromMinutes(1);
    private const int MaxFailures = 5;

    private readonly ConcurrentDictionary<string, AgentSession> _sessions = new();
    private readonly ConcurrentDictionary<Guid, FailureState> _failures = new();

    public AgentSession Create(User user)
    {
        var now = clock.GetUtcNow();

        var session = new AgentSession
        {
            Token = Convert.ToHexString(RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(),
            UserId = user.Id,
            Name = user.Name,
            Role = user.Role,
            ExpiresAt = now.Add(SessionLength),
            LastSeenAt = now,
        };

        _sessions[session.Token] = session;

        return session;
    }

    /// <summary>Valida y desliza la caducidad. Devuelve <c>null</c> si no sirve.</summary>
    public AgentSession? Validate(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || !_sessions.TryGetValue(token, out var session))
        {
            return null;
        }

        var now = clock.GetUtcNow();

        if (session.ExpiresAt <= now)
        {
            _sessions.TryRemove(token, out _);
            return null;
        }

        session.ExpiresAt = now.Add(SessionLength);
        session.LastSeenAt = now;

        return session;
    }

    public void Logout(string? token)
    {
        if (!string.IsNullOrWhiteSpace(token))
        {
            _sessions.TryRemove(token, out _);
        }
    }

    public bool IsLocked(Guid userId) =>
        _failures.TryGetValue(userId, out var state) && state.Until > clock.GetUtcNow();

    /// <summary>Registra un PIN incorrecto. Devuelve <c>true</c> si el usuario quedó bloqueado.</summary>
    public bool RegisterFailure(Guid userId)
    {
        var now = clock.GetUtcNow();
        var state = _failures.GetOrAdd(userId, _ => new FailureState());

        state.Count++;

        if (state.Count >= MaxFailures)
        {
            state.Count = 0;
            state.Until = now.Add(LockoutLength);
            return true;
        }

        return false;
    }

    public void ClearFailures(Guid userId) => _failures.TryRemove(userId, out _);

    private sealed class FailureState
    {
        public int Count { get; set; }

        public DateTimeOffset? Until { get; set; }
    }
}

public sealed record UserView(Guid Id, string Name, string Role);

public sealed record LoginOutcome(bool Success, AgentSession? Session, string? Error);

/// <summary>
/// Login por PIN de los usuarios de la caja.
/// </summary>
/// <remarks>
/// Se resuelve localmente: el hash vive en el SQLite de la terminal, así que un corte de
/// internet no impide entrar a cobrar.
/// </remarks>
public sealed class AuthService(LocalDbContext db, SessionStore sessions)
{
    public async Task<IReadOnlyList<UserView>> ListUsersAsync(CancellationToken cancellationToken)
    {
        var users = await db.Users
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return users
            .Select(x => new UserView(x.Id, x.Name, x.Role.ToString()))
            .ToList();
    }

    public async Task<LoginOutcome> LoginAsync(Guid userId, string pin, CancellationToken cancellationToken)
    {
        if (sessions.IsLocked(userId))
        {
            return new LoginOutcome(false, null, "bloqueado");
        }

        var user = await db.Users
            .FirstOrDefaultAsync(x => x.Id == userId && x.IsActive, cancellationToken)
            .ConfigureAwait(false);

        if (user is null)
        {
            return new LoginOutcome(false, null, "usuario_no_encontrado");
        }

        if (!PinHasher.Verify(pin, user.PinHash, user.PinSalt))
        {
            var locked = sessions.RegisterFailure(userId);

            return new LoginOutcome(false, null, locked ? "bloqueado" : "pin_incorrecto");
        }

        sessions.ClearFailures(userId);

        return new LoginOutcome(true, sessions.Create(user), null);
    }
}
