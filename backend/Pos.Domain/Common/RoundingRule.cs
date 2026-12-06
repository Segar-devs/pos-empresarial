namespace Pos.Domain.Common;

/// <summary>
/// Regla de redondeo aplicada al <b>precio unitario</b> en bolívares.
/// </summary>
/// <remarks>
/// En Venezuela el redondeo no es cosmético: define el precio de góndola y debe ser
/// reproducible en el ticket. Se expresa en unidades mínimas (céntimos) del importe.
/// </remarks>
public enum RoundingRule
{
    /// <summary>Sin redondeo: al céntimo.</summary>
    Cent = 1,

    /// <summary>Al múltiplo de 0,10 más cercano.</summary>
    Dime = 10,

    /// <summary>Al bolívar completo más cercano.</summary>
    Bolivar = 100,

    /// <summary>Hacia arriba al múltiplo de 0,10.</summary>
    UpDime = 11,

    /// <summary>Hacia arriba al bolívar completo.</summary>
    UpBolivar = 101,
}
