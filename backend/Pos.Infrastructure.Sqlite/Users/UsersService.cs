using Microsoft.EntityFrameworkCore;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Users;

public sealed record UserRow(Guid Id, string Name, string Role, bool IsActive);

public sealed class UserValidationException(string message) : Exception(message);

/// <summary>Alta, edición y baja de usuarios de la caja. Solo el administrador.</summary>
public sealed class UsersService(LocalDbContext db)
{
    public async Task<IReadOnlyList<UserRow>> ListAsync(bool includeInactive, CancellationToken cancellationToken)
    {
        var query = db.Users.AsNoTracking();

        if (!includeInactive)
        {
            query = query.Where(x => x.IsActive);
        }

        var users = await query
            .OrderBy(x => x.Name)
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        return users
            .Select(x => new UserRow(x.Id, x.Name, x.Role.ToString(), x.IsActive))
            .ToList();
    }

    public async Task<Guid> CreateAsync(
        string name,
        UserRole role,
        string pin,
        CancellationToken cancellationToken)
    {
        ValidarNombre(name);

        if (!PinHasher.IsValidPin(pin))
        {
            throw new UserValidationException("El PIN debe tener entre 4 y 8 dígitos.");
        }

        var name2 = name.Trim();

        if (await db.Users.AnyAsync(x => x.Name == name2 && x.IsActive, cancellationToken).ConfigureAwait(false))
        {
            throw new UserValidationException($"Ya existe un usuario activo llamado '{name2}'.");
        }

        var (hash, salt) = PinHasher.Hash(pin);

        var user = new User
        {
            Id = Guid.CreateVersion7(),
            Name = name2,
            Role = role,
            PinHash = hash,
            PinSalt = salt,
        };

        db.Users.Add(user);
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);

        return user.Id;
    }

    public async Task UpdateAsync(
        Guid id,
        string name,
        UserRole role,
        string? pin,
        CancellationToken cancellationToken)
    {
        ValidarNombre(name);

        var user = await db.Users
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new UserValidationException("El usuario no existe.");

        user.Name = name.Trim();
        user.Role = role;

        if (!string.IsNullOrWhiteSpace(pin))
        {
            if (!PinHasher.IsValidPin(pin))
            {
                throw new UserValidationException("El PIN debe tener entre 4 y 8 dígitos.");
            }

            var (hash, salt) = PinHasher.Hash(pin);
            user.PinHash = hash;
            user.PinSalt = salt;
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Baja lógica. No permite quedarse sin administrador ni desactivarse a sí mismo.</summary>
    public async Task DeactivateAsync(Guid id, Guid currentUserId, CancellationToken cancellationToken)
    {
        var user = await db.Users
            .FirstOrDefaultAsync(x => x.Id == id, cancellationToken)
            .ConfigureAwait(false)
            ?? throw new UserValidationException("El usuario no existe.");

        if (user.Id == currentUserId)
        {
            throw new UserValidationException("No puedes desactivar tu propio usuario.");
        }

        if (user.Role == UserRole.Owner)
        {
            var otrosOwners = await db.Users
                .CountAsync(x => x.Role == UserRole.Owner && x.IsActive && x.Id != id, cancellationToken)
                .ConfigureAwait(false);

            if (otrosOwners == 0)
            {
                throw new UserValidationException("Debe quedar al menos un administrador activo.");
            }
        }

        user.IsActive = false;
        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static void ValidarNombre(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new UserValidationException("El nombre es obligatorio.");
        }
    }
}
