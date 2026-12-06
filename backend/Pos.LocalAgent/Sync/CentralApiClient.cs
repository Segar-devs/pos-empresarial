using System.Net;
using System.Text.Json;
using Pos.Contracts.Sync;

namespace Pos.LocalAgent.Sync;

public sealed class CentralApiClient(HttpClient http, ILogger<CentralApiClient> logger) : ICentralApiClient
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PushAttempt> PushAsync(SyncPushRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http
                .PostAsJsonAsync("api/sync/push", request, Json, cancellationToken)
                .ConfigureAwait(false);

            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content
                    .ReadFromJsonAsync<SyncPushResult>(Json, cancellationToken)
                    .ConfigureAwait(false);

                return result is null
                    ? PushAttempt.Server("respuesta_vacia")
                    : PushAttempt.Ok(result);
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return PushAttempt.NotRegistered();
            }

            if (response.StatusCode == HttpStatusCode.Conflict)
            {
                var conflicto = await LeerConflictoAsync(response, cancellationToken).ConfigureAwait(false);

                return conflicto.Title == "secuencia_reutilizada"
                    ? PushAttempt.Collision(conflicto.Expected)
                    : PushAttempt.Gap(conflicto.Expected);
            }

            logger.LogWarning("Push rechazado con HTTP {Status}", (int)response.StatusCode);

            return PushAttempt.Server($"http_{(int)response.StatusCode}");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            // Servidor caído o LAN cortada: es el caso normal en el escenario B, no un error raro.
            return PushAttempt.Network(ex.Message);
        }
    }

    public async Task<bool> RegisterAsync(RegisterTerminalRequest request, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http
                .PostAsJsonAsync("api/terminals", request, Json, cancellationToken)
                .ConfigureAwait(false);

            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            logger.LogWarning("No se pudo registrar la terminal: {Error}", ex.Message);
            return false;
        }
    }

    public async Task<bool> PingAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync("health", cancellationToken).ConfigureAwait(false);
            return response.IsSuccessStatusCode;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return false;
        }
    }

    private static async Task<(string? Title, long? Expected)> LeerConflictoAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        try
        {
            using var document = JsonDocument.Parse(
                await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false));

            var root = document.RootElement;

            var title = root.TryGetProperty("title", out var titleElement)
                ? titleElement.GetString()
                : null;

            var expected = root.TryGetProperty("expectedSequence", out var expectedElement)
                ? expectedElement.GetInt64()
                : (long?)null;

            return (title, expected);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
