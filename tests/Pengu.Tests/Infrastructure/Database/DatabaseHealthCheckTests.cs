using System.Net;
using System.Net.Sockets;

using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;

using Testcontainers.PostgreSql;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Tests for <see cref="DatabaseHealthCheck"/>
/// </summary>
public class DatabaseHealthCheckTests
{
    #region Methods

    /// <summary>
    /// The health endpoint reports a database that refuses the connection
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnreachableDatabaseIsUnhealthy()
    {
        await using (var factory = PenguApplicationFactory.CreateWithoutDatabase())
        {
            using (var client = factory.CreateClient())
            {
                await AssertIsUnhealthyAsync(client);
            }
        }
    }

    /// <summary>
    /// The health endpoint reports a database that is lost while the application runs
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    [Trait("Category", "Integration")]
    public async Task StoppedDatabaseIsUnhealthy()
    {
        await using (var container = new PostgreSqlBuilder(PostgresFixture.Image).Build())
        {
            await container.StartAsync(TestContext.Current.CancellationToken);

            await using (var factory = new PenguApplicationFactory(container.GetConnectionString()))
            {
                using (var client = factory.CreateClient())
                {
                    using (var response = await client.GetAsync("/health", TestContext.Current.CancellationToken))
                    {
                        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                    }

                    await container.StopAsync(TestContext.Current.CancellationToken);

                    await AssertIsUnhealthyAsync(client);
                }
            }
        }
    }

    /// <summary>
    /// Simultaneous checks share one connection, and a later check opens a new one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SimultaneousChecksShareConnection()
    {
        using (var listener = new TcpListener(IPAddress.Loopback, 0))
        {
            listener.Start();

            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            var options = Options.Create(new DatabaseOptions
                                         {
                                             ConnectionString = $"Host=127.0.0.1;Port={port};Username=pengu;SSL Mode=Disable;GSS Encryption Mode=Disable"
                                         });
            var healthCheck = new DatabaseHealthCheck(options, NullLogger<DatabaseHealthCheck>.Instance);
            var context = new HealthCheckContext
                          {
                              Registration = new HealthCheckRegistration("database", healthCheck, null, null)
                          };

            for (var round = 0; round < 2; round++)
            {
                // The server does not answer, so the checks stay open until it closes the connection.
                var checks = Enumerable.Range(0, 20)
                                       .Select(_ => healthCheck.CheckHealthAsync(context, TestContext.Current.CancellationToken))
                                       .ToList();

                using (await listener.AcceptTcpClientAsync(TestContext.Current.CancellationToken))
                {
                    Assert.All(checks, check => Assert.False(check.IsCompleted));
                }

                var results = await Task.WhenAll(checks);

                Assert.All(results, result => Assert.Equal(HealthStatus.Unhealthy, result.Status));
                Assert.False(listener.Pending());
            }
        }
    }

    /// <summary>
    /// Asserts that the health endpoint reports an unhealthy application
    /// </summary>
    /// <param name="client">Client of the application</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertIsUnhealthyAsync(HttpClient client)
    {
        using (var response = await client.GetAsync("/health", TestContext.Current.CancellationToken))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal("Unhealthy", await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        }
    }

    #endregion // Methods
}