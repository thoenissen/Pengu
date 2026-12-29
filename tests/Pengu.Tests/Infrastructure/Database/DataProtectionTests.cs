using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Tests the Data Protection keys stored in the database
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class DataProtectionTests
{
    #region Fields

    /// <summary>
    /// Fixture that provides the databases
    /// </summary>
    private readonly PostgresFixture _fixture;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="DataProtectionTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public DataProtectionTests(PostgresFixture fixture)
    {
        _fixture = fixture;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// A restarted application decrypts values with the key of the database instead of creating a new one
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RestartedApplicationReusesKeys()
    {
        var connectionString = _fixture.CreateConnectionString();
        string protectedValue;
        string? key;

        await using (var factory = new PenguApplicationFactory(connectionString))
        {
            protectedValue = CreateProtector(factory.Services).Protect("value");
            key = await ReadSingleKeyAsync(factory.Services);
        }

        await using (var factory = new PenguApplicationFactory(connectionString))
        {
            Assert.Equal("value", CreateProtector(factory.Services).Unprotect(protectedValue));

            // Without the check of the table, keys in the home directory would let the test pass.
            Assert.NotNull(key);
            Assert.Equal(key, await ReadSingleKeyAsync(factory.Services));
        }
    }

    /// <summary>
    /// Creates the protector used by the test
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <returns>Protector</returns>
    private static IDataProtector CreateProtector(IServiceProvider services)
    {
        return services.GetRequiredService<IDataProtectionProvider>().CreateProtector("Test");
    }

    /// <summary>
    /// Reads the only key in the database
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <returns>Content of the key</returns>
    private static async Task<string?> ReadSingleKeyAsync(IServiceProvider services)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            var keys = await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                                  .DataProtectionKeys
                                                  .AsNoTracking()
                                                  .ToListAsync(TestContext.Current.CancellationToken);

            return Assert.Single(keys).Xml;
        }
    }

    #endregion // Methods
}