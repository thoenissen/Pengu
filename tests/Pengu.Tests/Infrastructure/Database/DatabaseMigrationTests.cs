using System.Net;
using System.Net.Sockets;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Npgsql;

using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;

using Testcontainers.PostgreSql;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Tests the start of the application with a database
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class DatabaseMigrationTests
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseMigrationTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public DatabaseMigrationTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The start creates the schema in an empty database
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task EmptyDatabaseGetsSchema()
    {
        await using (var factory = new PenguApplicationFactory(_fixture.CreateConnectionString()))
        {
            await AssertSchemaIsCompleteAsync(factory.Services);
        }
    }

    /// <summary>
    /// The start waits for a database that is not reachable yet
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StartWaitsForDatabase()
    {
        var port = FindFreePort();

        await using (var container = new PostgreSqlBuilder(PostgresFixture.Image).WithPortBinding(port, PostgreSqlBuilder.PostgreSqlPort).Build())
        {
            var connectionString = new NpgsqlConnectionStringBuilder
                                   {
                                       Host = "127.0.0.1",
                                       Port = port,
                                       Database = "pengu",
                                       Username = PostgreSqlBuilder.DefaultUsername,
                                       Password = PostgreSqlBuilder.DefaultPassword
                                   }.ConnectionString;

            var logger = new WarningLogger();

            await using (var factory = new PenguApplicationFactory(connectionString, logger))
            {
                // The factory blocks its caller until the application has started.
                var start = Task.Run(() => factory.Services, TestContext.Current.CancellationToken);

                await logger.WaitForWarningAsync(TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

                Assert.False(start.IsCompleted);

                await container.StartAsync(TestContext.Current.CancellationToken);

                var services = await start.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);

                await AssertSchemaIsCompleteAsync(services);
            }
        }
    }

    /// <summary>
    /// A wrong password stops the application, because waiting does not fix it
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task WrongPasswordStopsApplication()
    {
        var connectionString = new NpgsqlConnectionStringBuilder(_fixture.CreateConnectionString())
                               {
                                   Password = "wrong"
                               }.ConnectionString;

        var exception = await Assert.ThrowsAsync<PostgresException>(() => PenguEntryPoint.RunAsync(connectionString));

        Assert.Equal(PostgresErrorCodes.InvalidPassword, exception.SqlState);
    }

    /// <summary>
    /// Asserts that all migrations of the application are applied
    /// </summary>
    /// <param name="services">Services of the started application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertSchemaIsCompleteAsync(IServiceProvider services)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PenguDbContext>().Database;
            var migrations = database.GetMigrations().ToList();

            Assert.NotEmpty(migrations);
            Assert.Equal(migrations, await database.GetAppliedMigrationsAsync(TestContext.Current.CancellationToken));
        }
    }

    /// <summary>
    /// Finds a port of the host that is not in use
    /// </summary>
    /// <returns>Port</returns>
    private static int FindFreePort()
    {
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();

            return ((IPEndPoint)listener.LocalEndpoint).Port;
        }
    }

    #endregion // Methods
}