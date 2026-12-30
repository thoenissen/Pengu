using System.Security.Cryptography;

using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Database;
using Pengu.Tests.Hosting;
using Pengu.Tests.Infrastructure.Database;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchSettingsService"/>
/// </summary>
[Trait("Category", "Integration")]
[Collection<PostgresCollection>]
public class TwitchSettingsServiceTests
{
    #region Constants

    /// <summary>
    /// Client secret stored by the tests
    /// </summary>
    private const string ClientSecret = "placeholder-twitch-secret";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Connection string of the database of the test
    /// </summary>
    private readonly string _connectionString;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchSettingsServiceTests"/> class
    /// </summary>
    /// <param name="fixture">Fixture that provides the databases</param>
    public TwitchSettingsServiceTests(PostgresFixture fixture)
    {
        _connectionString = fixture.CreateConnectionString();
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The running application uses saved and changed credentials immediately, and a restarted one still has them
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SavedCredentialsApplyImmediatelyAndSurviveRestart()
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            Assert.Equal(TwitchSettingsErrors.None, await SaveAsync(factory.Services, " first ", $" {ClientSecret} "));
            await AssertCredentialsAsync(factory.Services, "first", ClientSecret);

            Assert.Equal(TwitchSettingsErrors.None, await SaveAsync(factory.Services, "second", "other-secret"));
            await AssertCredentialsAsync(factory.Services, "second", "other-secret");
        }

        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            await AssertCredentialsAsync(factory.Services, "second", "other-secret");
        }
    }

    /// <summary>
    /// The database contains the client secret only in encrypted form
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SecretIsEncrypted()
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            await SaveAsync(factory.Services, "client", ClientSecret);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var settings = await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                                          .Settings
                                                          .ToDictionaryAsync(setting => setting.Key, setting => setting.Value, TestContext.Current.CancellationToken);

                Assert.Equal(2, settings.Count);
                Assert.Equal("client", settings[TwitchSettingsService.ClientIdKey]);
                Assert.NotEmpty(settings[TwitchSettingsService.ClientSecretKey]);
                Assert.DoesNotContain(ClientSecret, settings[TwitchSettingsService.ClientSecretKey], StringComparison.OrdinalIgnoreCase);
            }

            await AssertCredentialsAsync(factory.Services, "client", ClientSecret);
        }
    }

    /// <summary>
    /// Saving without a client secret changes the client ID and keeps the stored secret
    /// </summary>
    /// <param name="clientSecret">Client secret</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public async Task EmptySecretKeepsStoredOne(string? clientSecret)
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            await SaveAsync(factory.Services, "first", ClientSecret);

            Assert.Equal(TwitchSettingsErrors.None, await SaveAsync(factory.Services, "second", clientSecret));
            await AssertCredentialsAsync(factory.Services, "second", ClientSecret);
        }
    }

    /// <summary>
    /// Incomplete input is reported and nothing of it is stored
    /// </summary>
    /// <param name="clientId">Client ID</param>
    /// <param name="clientSecret">Client secret</param>
    /// <param name="expected">Expected errors</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null, null, TwitchSettingsErrors.MissingClientId | TwitchSettingsErrors.MissingClientSecret)]
    [InlineData(" ", ClientSecret, TwitchSettingsErrors.MissingClientId)]
    [InlineData("client", " ", TwitchSettingsErrors.MissingClientSecret)]
    public async Task IncompleteInputIsNotStored(string? clientId, string? clientSecret, TwitchSettingsErrors expected)
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            Assert.Equal(expected, await SaveAsync(factory.Services, clientId, clientSecret));

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                Assert.Empty(await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                                        .Settings
                                                        .ToListAsync(TestContext.Current.CancellationToken));
            }
        }
    }

    /// <summary>
    /// There are no credentials while the client ID, the client secret or both are missing
    /// </summary>
    /// <param name="storedKey">Key of the only stored setting, or <see langword="null"/> for an empty database</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null)]
    [InlineData(TwitchSettingsService.ClientIdKey)]
    [InlineData(TwitchSettingsService.ClientSecretKey)]
    public async Task IncompleteCredentialsAreNotReturned(string? storedKey)
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                if (storedKey != null)
                {
                    var context = scope.ServiceProvider.GetRequiredService<PenguDbContext>();

                    context.Settings.Add(new Setting
                                         {
                                             Key = storedKey,
                                             Value = storedKey == TwitchSettingsService.ClientSecretKey
                                                         ? scope.ServiceProvider.GetRequiredService<IDataProtectionProvider>()
                                                                                .CreateProtector("Pengu.Settings", TwitchSettingsService.ClientSecretKey)
                                                                                .Protect("value")
                                                         : "value"
                                         });

                    await context.SaveChangesAsync(TestContext.Current.CancellationToken);
                }

                var service = scope.ServiceProvider.GetRequiredService<TwitchSettingsService>();
                var status = await service.GetStatusAsync(TestContext.Current.CancellationToken);

                Assert.Null(await service.GetCredentialsAsync(TestContext.Current.CancellationToken));
                Assert.Equal(storedKey == TwitchSettingsService.ClientIdKey ? "value" : null, status.ClientId);
                Assert.Equal(storedKey == TwitchSettingsService.ClientSecretKey, status.IsClientSecretSet);
            }
        }
    }

    /// <summary>
    /// A client secret that cannot be decrypted counts as not set and can be replaced
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UndecryptableSecretCountsAsMissing()
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            await SaveAsync(factory.Services, "client", ClientSecret);

            await using (var scope = factory.Services.CreateAsyncScope())
            {
                await scope.ServiceProvider.GetRequiredService<PenguDbContext>()
                                           .Settings
                                           .Where(setting => setting.Key == TwitchSettingsService.ClientSecretKey)
                                           .ExecuteUpdateAsync(setters => setters.SetProperty(setting => setting.Value, "not encrypted"), TestContext.Current.CancellationToken);

                var service = scope.ServiceProvider.GetRequiredService<TwitchSettingsService>();
                var status = await service.GetStatusAsync(TestContext.Current.CancellationToken);

                Assert.Equal("client", status.ClientId);
                Assert.False(status.IsClientSecretSet);
                Assert.Null(await service.GetCredentialsAsync(TestContext.Current.CancellationToken));
            }

            Assert.Equal(TwitchSettingsErrors.MissingClientSecret, await SaveAsync(factory.Services, "client", null));
            Assert.Equal(TwitchSettingsErrors.None, await SaveAsync(factory.Services, "client", ClientSecret));
            await AssertCredentialsAsync(factory.Services, "client", ClientSecret);
        }
    }

    /// <summary>
    /// A client secret does not count as missing when the keys cannot be read from the database
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnreadableKeysAreNoMissingSecret()
    {
        await using (var factory = new PenguApplicationFactory(_connectionString))
        {
            await SaveAsync(factory.Services, "client", ClientSecret);
        }

        var failures = new DatabaseFailureInterceptor
                       {
                           Selector = command => command.Contains("DataProtectionKeys", StringComparison.Ordinal)
                       };

        await using (var factory = new PenguApplicationFactory(_connectionString)
                                   {
                                       DatabaseFailures = failures
                                   })
        {
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var service = scope.ServiceProvider.GetRequiredService<TwitchSettingsService>();

                await Assert.ThrowsAsync<CryptographicException>(() => service.GetCredentialsAsync(TestContext.Current.CancellationToken));
            }

            failures.Selector = null;

            await AssertCredentialsAsync(factory.Services, "client", ClientSecret);
        }
    }

    /// <summary>
    /// Saves the settings in a scope of their own, like a request
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <param name="clientId">Client ID</param>
    /// <param name="clientSecret">Client secret</param>
    /// <returns>Errors</returns>
    private static async Task<TwitchSettingsErrors> SaveAsync(IServiceProvider services, string? clientId, string? clientSecret)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            return await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                              .SaveAsync(clientId, clientSecret, TestContext.Current.CancellationToken);
        }
    }

    /// <summary>
    /// Asserts the credentials that a new scope reads
    /// </summary>
    /// <param name="services">Services of the application</param>
    /// <param name="clientId">Expected client ID</param>
    /// <param name="clientSecret">Expected client secret</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static async Task AssertCredentialsAsync(IServiceProvider services, string clientId, string clientSecret)
    {
        await using (var scope = services.CreateAsyncScope())
        {
            var credentials = await scope.ServiceProvider.GetRequiredService<TwitchSettingsService>()
                                                         .GetCredentialsAsync(TestContext.Current.CancellationToken);

            Assert.NotNull(credentials);
            Assert.Equal(clientId, credentials.ClientId);
            Assert.Equal(clientSecret, credentials.ClientSecret);
        }
    }

    #endregion // Methods
}