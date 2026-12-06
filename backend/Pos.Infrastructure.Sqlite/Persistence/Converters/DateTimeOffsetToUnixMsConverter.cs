using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Pos.Infrastructure.Sqlite.Persistence.Converters;

/// <summary>
/// Guarda instantes como milisegundos Unix (entero).
/// </summary>
/// <remarks>
/// EF Core mapea <see cref="DateTimeOffset"/> a TEXT en SQLite, y comparar u ordenar texto de
/// fechas no es fiable. Un entero ordena correctamente y permite índices útiles para el Outbox.
/// </remarks>
public sealed class DateTimeOffsetToUnixMsConverter : ValueConverter<DateTimeOffset, long>
{
    public DateTimeOffsetToUnixMsConverter()
        : base(v => v.ToUnixTimeMilliseconds(), v => DateTimeOffset.FromUnixTimeMilliseconds(v))
    {
    }
}

/// <inheritdoc cref="DateTimeOffsetToUnixMsConverter"/>
public sealed class NullableDateTimeOffsetToUnixMsConverter : ValueConverter<DateTimeOffset?, long?>
{
    public NullableDateTimeOffsetToUnixMsConverter()
        : base(
            v => v.HasValue ? v.Value.ToUnixTimeMilliseconds() : null,
            v => v.HasValue ? DateTimeOffset.FromUnixTimeMilliseconds(v.Value) : null)
    {
    }
}
