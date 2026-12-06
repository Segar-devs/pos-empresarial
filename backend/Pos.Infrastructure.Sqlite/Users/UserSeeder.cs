using Microsoft.EntityFrameworkCore;
using Pos.Domain.Users;
using Pos.Infrastructure.Sqlite.Persistence;

namespace Pos.Infrastructure.Sqlite.Users;

/// <summary>
/// Usuarios de demostración. En producción se crean desde el panel del dueño y se replican a las
/// cajas; aquí solo permiten operar desde el primer arranque.
/// </summary>
public static class UserSeeder
{
    public static async Task SeedIfEmptyAsync(LocalDbContext db, CancellationToken cancellationToken = default)
    {
        if (await db.Users.AnyAsync(cancellationToken).ConfigureAwait(false))
        {
            return;
        }

        db.Users.AddRange(
            Crear("Dueño", UserRole.Owner, "1111"),
            Crear("Luis", UserRole.Supervisor, "2222"),
            Crear("Ana", UserRole.Cashier, "1234"));

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    private static User Crear(string name, UserRole role, string pin)
    {
        var (hash, salt) = PinHasher.Hash(pin);

        return new User
        {
            Id = Guid.CreateVersion7(),
            Name = name,
            Role = role,
            PinHash = hash,
            PinSalt = salt,
        };
    }
}
