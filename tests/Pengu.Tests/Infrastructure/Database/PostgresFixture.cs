using Npgsql;

using Testcontainers.PostgreSql;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Runs a PostgreSQL server as a container
/// </summary>
public sealed class PostgresFixture : IAsyncLifetime
{
    #region Constants

    /// <summary>
    /// Image of the PostgreSQL server
    /// </summary>
    public const string Image = "postgres:18";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Container running the server
    /// </summary>
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder(Image).Build();

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Creates a connection string with a new database name; the migration creates the database
    /// </summary>
    /// <returns>Connection string</returns>
    public string CreateConnectionString()
    {
        return new NpgsqlConnectionStringBuilder(_container.GetConnectionString())
               {
                   Database = $"pengu_{Guid.NewGuid():N}",

                   // Every database has a connection pool of its own, which would keep its connections long after the test.
                   // The server allows only 100 connections.
                   ConnectionIdleLifetime = 1,
                   ConnectionPruningInterval = 1
               }.ConnectionString;
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);
    }

    #endregion // IAsyncLifetime

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _container.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}