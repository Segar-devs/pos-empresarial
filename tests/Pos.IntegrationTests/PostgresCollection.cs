namespace Pos.IntegrationTests;

/// <summary>
/// Comparte una sola base de pruebas entre todas las clases de la colección: el fixture la
/// borra y la migra al iniciar, así que no puede haber dos corriendo a la vez.
/// </summary>
[CollectionDefinition("postgres")]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>
{
}
