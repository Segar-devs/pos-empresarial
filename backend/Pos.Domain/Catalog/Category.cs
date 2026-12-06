namespace Pos.Domain.Catalog;

/// <summary>Agrupación de productos para navegar el catálogo en el POS.</summary>
public sealed class Category
{
    public Guid Id { get; init; }

    public required string Name { get; init; }

    public int SortOrder { get; init; }

    public bool IsActive { get; init; } = true;
}
