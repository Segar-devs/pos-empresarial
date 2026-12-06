using System.Net.Http.Headers;

namespace Pos.Infrastructure.Sqlite.Rates;

/// <summary>
/// Descarga la portada del BCV y extrae las tasas publicadas.
/// </summary>
/// <remarks>
/// El sitio no es una API: se pide el HTML con un <c>User-Agent</c> de navegador porque el BCV
/// rechaza clientes sin él, y se tolera que la respuesta tarde (el tiempo límite se configura).
/// </remarks>
public sealed class BcvSiteClient(HttpClient http) : IBcvRateSource
{
    public string Name => "BCV";

    public async Task<BcvRates> FetchAsync(CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, string.Empty);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
        request.Headers.AcceptLanguage.Add(new StringWithQualityHeaderValue("es-VE"));
        request.Headers.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) POS-Empresarial/1.0");

        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken)
            .ConfigureAwait(false);

        response.EnsureSuccessStatusCode();

        var html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        var rates = BcvSiteParser.Parse(html);

        if (!rates.HasAny)
        {
            // Una página de mantenimiento o un cambio de maquetación no puede pasar por "sin
            // tasas nuevas": tiene que quedar registrado como error visible.
            throw new InvalidOperationException(
                "El sitio del BCV respondió, pero no se encontraron las tasas del dólar ni del euro.");
        }

        return rates;
    }
}
