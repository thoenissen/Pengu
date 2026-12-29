namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Collection of the tests that share one PostgreSQL container
/// </summary>
[CollectionDefinition]
public sealed class PostgresCollection : ICollectionFixture<PostgresFixture>;