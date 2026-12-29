using Pengu.Infrastructure.Bot;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Tests <see cref="BotService"/> with the real Discord client against a replaced REST API and gateway
/// </summary>
public sealed class BotServiceTests : IAsyncDisposable
{
    #region Fields

    /// <summary>
    /// Factory of the application under test
    /// </summary>
    private readonly PenguApplicationFactory _factory;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="BotServiceTests"/> class
    /// </summary>
    public BotServiceTests()
    {
        _factory = PenguApplicationFactory.CreateWithoutDatabase();
        _factory.RunsBot = true;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// The commands are registered for the configured server, and the global ones of earlier versions are removed
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task CommandsAreRegisteredForConfiguredServer()
    {
        using (_factory.CreateClient())
        {
            var globalRequest = await WaitForRegistrationAsync();
            var serverRequest = Assert.Single(_factory.Discord.Requests,
                                              request => request.Method == "PUT"
                                                         && request.Endpoint == $"applications/{DiscordRestClientStub.ApplicationId}/guilds/{DiscordRestClientStub.ServerId}/commands");

            Assert.Contains("\"ping\"", serverRequest.Content, StringComparison.Ordinal);
            Assert.Equal("[]", globalRequest.Content);
        }
    }

    /// <summary>
    /// Interactions of other servers and direct messages are not answered
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task OnlyConfiguredServerIsServed()
    {
        using (_factory.CreateClient())
        {
            await WaitForRegistrationAsync();
            await _factory.Gateway.SendPingAsync(DiscordRestClientStub.ServerId + 1, "other");
            await _factory.Gateway.SendPingAsync(null, "direct");
            await _factory.Gateway.SendPingAsync(DiscordRestClientStub.ServerId, "configured");
            await _factory.Discord.WaitForRequestAsync(IsCallback);

            // Interactions run concurrently, so the answer to an earlier one could follow.
            await Task.Delay(TimeSpan.FromMilliseconds(500), TestContext.Current.CancellationToken);

            var callback = Assert.Single(_factory.Discord.Requests, IsCallback);

            Assert.Contains("/configured/", callback.Endpoint, StringComparison.Ordinal);
            Assert.Contains("Pong!", callback.Content, StringComparison.Ordinal);
        }
    }

    /// <summary>
    /// Checks whether a request answers an interaction
    /// </summary>
    /// <param name="request">Request</param>
    /// <returns><see langword="true"/> when the request answers an interaction</returns>
    private static bool IsCallback(DiscordRequest request)
    {
        return request.Endpoint.Contains("/callback", StringComparison.Ordinal);
    }

    /// <summary>
    /// Waits for the last request of the registration
    /// </summary>
    /// <returns>Request that replaces the global commands</returns>
    private async Task<DiscordRequest> WaitForRegistrationAsync()
    {
        return await _factory.Discord.WaitForRequestAsync(request => request.Method == "PUT"
                                                                     && request.Endpoint == $"applications/{DiscordRestClientStub.ApplicationId}/commands");
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _factory.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}