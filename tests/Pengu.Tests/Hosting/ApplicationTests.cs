using System.Net;

using Pengu.Tests.Infrastructure.Bot;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests the web application as a signed-in administrator, without a database
/// </summary>
public class ApplicationTests : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory = PenguApplicationFactory.CreateWithoutDatabase();

    #endregion // Fields

    #region Methods

    /// <summary>
    /// The start page shows the state of the bot, although the live channels cannot be read
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StartPageShowsBotStatus()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            var content = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            Assert.Contains("Disconnected", content, StringComparison.Ordinal);
            Assert.Contains("The live channels are not available.", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An unknown path answers with the not found page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownPathShowsNotFoundPage()
    {
        using (var client = await _factory.SignInAsync(DiscordRestClientStub.AdministratorId))
        {
            using (var response = await client.GetAsync("/unknown", TestContext.Current.CancellationToken))
            {
                var content = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);

                Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
                Assert.Contains("The page does not exist.", content, StringComparison.Ordinal);
            }
        }
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();

        GC.SuppressFinalize(this);
    }

    #endregion // IAsyncDisposable
}