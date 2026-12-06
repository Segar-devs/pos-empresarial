using System.Security.Cryptography;

namespace Pos.Domain.Users;

public enum UserRole
{
    Cashier = 0,
    Supervisor = 1,
    Owner = 2,
}

/// <summary>
/// Persona que opera la caja. El PIN se guarda como hash con sal, nunca en claro.
/// </summary>
/// <remarks>
/// La jerarquía es acumulativa: el dueño puede todo lo del supervisor, y el supervisor todo lo
/// del cajero. El agente es quien la aplica; que un botón esté oculto no es seguridad.
/// </remarks>
public sealed class User
{
    public Guid Id { get; init; }

    public required string Name { get; set; }

    public UserRole Role { get; set; }

    public required string PinHash { get; set; }

    public required string PinSalt { get; set; }

    public bool IsActive { get; set; } = true;

    public bool CanManage => Role >= UserRole.Supervisor;

    public bool IsOwner => Role == UserRole.Owner;
}

/// <summary>Hash de PIN con PBKDF2-SHA256 y sal aleatoria.</summary>
public static class PinHasher
{
    private const int Iterations = 100_000;
    private const int SaltSize = 16;
    private const int KeySize = 32;

    public static (string Hash, string Salt) Hash(string pin)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(pin);

        var salt = RandomNumberGenerator.GetBytes(SaltSize);

        var key = Rfc2898DeriveBytes.Pbkdf2(
            pin,
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);

        return (Convert.ToBase64String(key), Convert.ToBase64String(salt));
    }

    /// <summary>Compara en tiempo constante: el tiempo de respuesta no debe filtrar el PIN.</summary>
    public static bool Verify(string pin, string hash, string salt)
    {
        if (string.IsNullOrWhiteSpace(pin) || string.IsNullOrWhiteSpace(hash) || string.IsNullOrWhiteSpace(salt))
        {
            return false;
        }

        try
        {
            var expected = Convert.FromBase64String(hash);
            var saltBytes = Convert.FromBase64String(salt);

            var actual = Rfc2898DeriveBytes.Pbkdf2(
                pin,
                saltBytes,
                Iterations,
                HashAlgorithmName.SHA256,
                expected.Length);

            return CryptographicOperations.FixedTimeEquals(expected, actual);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>Un PIN de cajero es corto; se exigen al menos 4 dígitos.</summary>
    public static bool IsValidPin(string? pin) =>
        pin is { Length: >= 4 and <= 8 } && pin.All(char.IsAsciiDigit);
}
