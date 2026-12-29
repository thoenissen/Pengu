using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests the health endpoint of an application with a database
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class HealthEndpointTests
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="HealthEndpointTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public HealthEndpointTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The health endpoint reports a healthy application
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task HealthEndpointIsHealthy()
    {
        await using (var factory = new PenguApplicationFactory(_fixture.CreateConnectionString()))
        {
            using (var client = factory.CreateClient())
            {
                Assert.Equal("Healthy", await client.GetStringAsync("/health", TestContext.Current.CancellationToken));
            }
        }
    }

    #endregion // Methods
}