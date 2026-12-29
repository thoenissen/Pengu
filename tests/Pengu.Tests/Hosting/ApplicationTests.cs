using System.Net;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Tests the web application without a configured Discord token and without a database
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
    /// The start page shows that the bot is not configured
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task StartPageShowsBotStatus()
    {
        using (var client = _factory.CreateClient())
        {
            var content = await client.GetStringAsync("/", TestContext.Current.CancellationToken);

            Assert.Contains("Not configured", content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// An unknown path answers with the not found page
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UnknownPathShowsNotFoundPage()
    {
        using (var client = _factory.CreateClient())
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