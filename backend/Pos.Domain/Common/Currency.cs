namespace Pos.Domain.Common;

/// <summary>Monedas soportadas por el negocio.</summary>
public enum Currency
{
    /// <summary>Bolívar. Moneda de cuenta del negocio.</summary>
    VES = 0,

    /// <summary>Dólar estadounidense. Referencia de precio habitual.</summary>
    USD = 1,

    /// <summary>Euro. Referencia de precio alternativa.</summary>
    EUR = 2,
}
