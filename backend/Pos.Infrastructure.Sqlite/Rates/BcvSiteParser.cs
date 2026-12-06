using System.Globalization;
using System.Text.RegularExpressions;

namespace Pos.Infrastructure.Sqlite.Rates;

/// <summary>Tasas que publica el BCV para una fecha valor.</summary>
public sealed record BcvRates(decimal? Usd, decimal? Eur, DateOnly? ValidityDate)
{
    public bool HasAny => Usd is > 0m || Eur is > 0m;
}

/// <summary>
/// Lee las tasas del sitio del Banco Central de Venezuela.
/// </summary>
/// <remarks>
/// <para>
/// El BCV no publica una API: la tasa está en el HTML de la portada, dentro de los bloques
/// <c>id="dolar"</c> e <c>id="euro"</c>, en un <c>&lt;strong&gt;</c>. Este lector está aislado y
/// probado contra el HTML real para que un cambio de maquetación se detecte en una prueba y no en
/// una caja cobrando mal.
/// </para>
/// <para>
/// Los números vienen en formato venezolano: coma decimal y punto de miles (`1.010,56078251`).
/// </para>
/// </remarks>
public static class BcvSiteParser
{
    private static readonly Regex StrongValue = new(
        @"<strong[^>]*>\s*(?<value>[^<]+?)\s*</strong>",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private static readonly Regex ValueDate = new(
        @"content=""(?<date>\d{4}-\d{2}-\d{2})",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static BcvRates Parse(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return new BcvRates(null, null, null);
        }

        return new BcvRates(
            RateOf(html, "dolar"),
            RateOf(html, "euro"),
            DateOf(html));
    }

    /// <summary>Convierte `914,02` o `1.010,56` a número sin depender de la cultura del proceso.</summary>
    public static decimal? ToDecimal(string? text)
    {
        var clean = (text ?? string.Empty)
            .Replace("\u00A0", string.Empty, StringComparison.Ordinal)
            .Trim();

        if (clean.Length == 0)
        {
            return null;
        }

        // El formato del BCV es es-VE: punto de miles y coma decimal.
        if (decimal.TryParse(clean, NumberStyles.Number, CultureInfo.GetCultureInfo("es-VE"), out var venezolano))
        {
            return venezolano > 0m ? venezolano : null;
        }

        if (decimal.TryParse(clean, NumberStyles.Number, CultureInfo.InvariantCulture, out var invariante))
        {
            return invariante > 0m ? invariante : null;
        }

        return null;
    }

    private static decimal? RateOf(string html, string id)
    {
        var block = BlockOf(html, id);

        if (block is null)
        {
            return null;
        }

        var match = StrongValue.Match(block);

        return match.Success ? ToDecimal(match.Groups["value"].Value) : null;
    }

    /// <summary>Recorta el bloque de una divisa: desde su id hasta el siguiente bloque.</summary>
    private static string? BlockOf(string html, string id)
    {
        var marker = $"id=\"{id}\"";
        var start = html.IndexOf(marker, StringComparison.OrdinalIgnoreCase);

        if (start < 0)
        {
            return null;
        }

        var next = html.IndexOf("<div id=\"", start + marker.Length, StringComparison.OrdinalIgnoreCase);

        return next < 0 ? html[start..] : html[start..next];
    }

    /// <summary>Fecha valor que el BCV declara para esas tasas (`2026-11-16`).</summary>
    private static DateOnly? DateOf(string html)
    {
        var marker = "property=\"dc:date\"";
        var start = html.IndexOf(marker, StringComparison.OrdinalIgnoreCase);

        if (start < 0)
        {
            return null;
        }

        var chunk = html[start..Math.Min(html.Length, start + 200)];
        var match = ValueDate.Match(chunk);

        if (!match.Success)
        {
            return null;
        }

        return DateOnly.TryParseExact(
            match.Groups["date"].Value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var date)
            ? date
            : null;
    }
}
