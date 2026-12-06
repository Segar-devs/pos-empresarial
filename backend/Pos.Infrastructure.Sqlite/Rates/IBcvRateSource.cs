namespace Pos.Infrastructure.Sqlite.Rates;

/// <summary>
/// De dónde salen las tasas. Hoy hay una implementación (el sitio del BCV); una API oficial o un
/// convenio con un proveedor entra como otra implementación sin tocar el resto del POS.
/// </summary>
public interface IBcvRateSource
{
    /// <summary>Nombre corto para mostrar en la interfaz: `BCV`.</summary>
    string Name { get; }

    Task<BcvRates> FetchAsync(CancellationToken cancellationToken);
}
