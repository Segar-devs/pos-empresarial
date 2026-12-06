namespace Pos.Domain.Common;

/// <summary>
/// Cantidad vendida, almacenada en milésimas (1,350 kg = 1350).
/// </summary>
/// <remarks>
/// Se usa un entero escalado en lugar de <c>decimal</c> por la misma razón que
/// <see cref="Money"/>: SQLite mapea <c>decimal</c> a TEXT y las sumas de existencias en SQL
/// dejarían de ser fiables.
/// </remarks>
public readonly record struct Quantity : IComparable<Quantity>
{
    /// <summary>Factor de escala: 1000 milésimas por unidad.</summary>
    public const int Scale = 1000;

    /// <summary>Cantidad en milésimas. 1,350 kg = 1350.</summary>
    public long Milli { get; init; }

    public Quantity(long milli) => Milli = milli;

    public static Quantity Zero => new(0);

    public static Quantity FromDecimal(decimal value)
        => new((long)decimal.Round(value * Scale, 0, MidpointRounding.AwayFromZero));

    public decimal ToDecimal() => Milli / (decimal)Scale;

    public bool IsZero => Milli == 0;
    public bool IsPositive => Milli > 0;
    public bool IsNegative => Milli < 0;

    public Quantity Add(Quantity other) => this with { Milli = Milli + other.Milli };

    public Quantity Subtract(Quantity other) => this with { Milli = Milli - other.Milli };

    public Quantity Negate() => this with { Milli = -Milli };

    public int CompareTo(Quantity other) => Milli.CompareTo(other.Milli);

    public override string ToString() => $"{ToDecimal():0.###}";
}
