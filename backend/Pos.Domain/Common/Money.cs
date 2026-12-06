namespace Pos.Domain.Common;

/// <summary>
/// Importe monetario exacto, almacenado en unidades mínimas (céntimos).
/// </summary>
/// <remarks>
/// <para>
/// Nunca se usa <see cref="double"/> ni <see cref="float"/> para dinero. En persistencia se
/// guarda como <see cref="long"/> (<see cref="Minor"/>) para que SQLite pueda ordenar y sumar
/// sin el mapeo <c>decimal</c> → TEXT que rompe las agregaciones.
/// </para>
/// <para>
/// Operar dos monedas distintas lanza <see cref="InvalidOperationException"/>: un importe siempre
/// lleva su moneda.
/// </para>
/// </remarks>
public readonly record struct Money : IComparable<Money>, IEquatable<Money>
{
    /// <summary>Importe en unidades mínimas. 12,34 USD = 1234.</summary>
    public long Minor { get; init; }

    /// <summary>Moneda del importe.</summary>
    public Currency Currency { get; init; }

    public Money(long minor, Currency currency)
    {
        Minor = minor;
        Currency = currency;
    }

    public static Money Zero(Currency currency) => new(0, currency);

    /// <summary>Construye desde un decimal exacto (12,34 → 1234).</summary>
    public static Money FromDecimal(decimal amount, Currency currency, MidpointRounding mode = MidpointRounding.AwayFromZero)
        => new((long)decimal.Round(amount * 100m, 0, mode), currency);

    /// <summary>Representación decimal para informes. Nunca para cálculos intermedios.</summary>
    public decimal ToDecimal() => Minor / 100m;

    public bool IsZero => Minor == 0;
    public bool IsNegative => Minor < 0;

    public Money Add(Money other)
    {
        RequireSame(other);
        return this with { Minor = Minor + other.Minor };
    }

    public Money Subtract(Money other)
    {
        RequireSame(other);
        return this with { Minor = Minor - other.Minor };
    }

    public Money Negate() => this with { Minor = -Minor };

    /// <summary>Multiplica por un factor (cantidad, tasa de impuesto, tasa de cambio).</summary>
    public Money Multiply(decimal factor, MidpointRounding mode = MidpointRounding.AwayFromZero)
        => new((long)decimal.Round(Minor * factor, 0, mode), Currency);

    /// <summary>Aplica la regla de redondeo de góndola al importe.</summary>
    public Money Round(RoundingRule rule)
    {
        if (rule is RoundingRule.Cent)
        {
            return this;
        }

        var step = rule switch
        {
            RoundingRule.Dime or RoundingRule.UpDime => 10L,
            _ => 100L,
        };

        var up = rule is RoundingRule.UpDime or RoundingRule.UpBolivar;
        var sign = Math.Sign(Minor);
        var abs = Math.Abs(Minor);

        var rounded = up
            ? (abs + step - 1) / step * step
            : (long)Math.Round(abs / (double)step, MidpointRounding.AwayFromZero) * step;

        return this with { Minor = sign * rounded };
    }

    public int CompareTo(Money other)
    {
        RequireSame(other);
        return Minor.CompareTo(other.Minor);
    }

    public bool Equals(Money other) => Minor == other.Minor && Currency == other.Currency;

    public override int GetHashCode() => HashCode.Combine(Minor, Currency);

    public override string ToString() => $"{ToDecimal():0.00} {Currency}";

    private void RequireSame(Money other)
    {
        if (Currency != other.Currency)
        {
            throw new InvalidOperationException(
                $"No se pueden operar monedas distintas: {Currency} y {other.Currency}.");
        }
    }
}
