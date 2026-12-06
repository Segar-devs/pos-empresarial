using System.Security.Cryptography;

namespace Pos.LocalAgent.Security;

/// <summary>Obtiene o genera el token compartido entre Electron y el agente.</summary>
public static class AgentToken
{
    public static string Resolve(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "PosAgent");

        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "agent.token");

        if (File.Exists(file))
        {
            var existing = File.ReadAllText(file).Trim();
            if (existing.Length > 0)
            {
                return existing;
            }
        }

        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        File.WriteAllText(file, token);

        return token;
    }

    public static string TokenPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "PosAgent",
        "agent.token");
}
