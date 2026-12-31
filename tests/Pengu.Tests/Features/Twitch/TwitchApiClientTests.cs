using System.Net;

using Microsoft.Extensions.DependencyInjection;

using Pengu.Features.Twitch;
using Pengu.Features.Twitch.Api;
using Pengu.Tests.Hosting;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchApiClient"/> and <see cref="TwitchTokenProvider"/>
/// </summary>
public sealed class TwitchApiClientTests : IAsyncLifetime
{
    #region Fields

    /// <summary>
    /// Valid credentials
    /// </summary>
    private static readonly TwitchCredentials _credentials = new()
                                                             {
                                                                 ClientId = TwitchServerStub.ClientId,
                                                                 ClientSecret = TwitchServerStub.ClientSecret
                                                             };

    /// <summary>
    /// Clock
    /// </summary>
    private readonly ManualTimeProvider _clock = new();

    /// <summary>
    /// Server that replaces Twitch
    /// </summary>
    private TwitchServerStub _twitch = null!;

    /// <summary>
    /// Services of the feature
    /// </summary>
    private ServiceProvider _services = null!;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Client under test
    /// </summary>
    private TwitchApiClient Client => _services.GetRequiredService<TwitchApiClient>();

    #endregion // Properties

    #region Methods

    /// <summary>
    /// A token is reused until shortly before it expires
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task TokenIsRenewedBeforeItExpires()
    {
        _twitch.TokenLifetimeSeconds = 3600;

        await GetConduitsAsync();

        _clock.Advance(TimeSpan.FromMinutes(54));

        await GetConduitsAsync();

        Assert.Equal(1, _twitch.CountRequests(TwitchServerStub.TokenRequest));

        _clock.Advance(TimeSpan.FromMinutes(2));

        await GetConduitsAsync();

        Assert.Equal(2, _twitch.CountRequests(TwitchServerStub.TokenRequest));
    }

    /// <summary>
    /// Changed credentials get a token of their own
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task TokenBelongsToCredentials()
    {
        await GetConduitsAsync();
        await Client.GetConduitsAsync(new TwitchCredentials
                                      {
                                          ClientId = TwitchServerStub.OtherClientId,
                                          ClientSecret = TwitchServerStub.ClientSecret
                                      },
                                      TestContext.Current.CancellationToken);

        Assert.Equal(2, _twitch.CountRequests(TwitchServerStub.TokenRequest));
    }

    /// <summary>
    /// Simultaneous callers share one request for a token
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task SimultaneousCallersShareToken()
    {
        await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => GetConduitsAsync()));

        Assert.Equal(1, _twitch.CountRequests(TwitchServerStub.TokenRequest));
    }

    /// <summary>
    /// A game is found by a name with characters that have a meaning in an address, and an unknown one is no failure
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task GameIsFoundByName()
    {
        const string name = "Command & Conquer: Red Alert + Ünïcode #1 100%?";

        var game = await Client.GetGameAsync(_credentials, name, TestContext.Current.CancellationToken);

        Assert.Equal(name, game?.Name);
        Assert.EndsWith("/{width}x{height}.jpg", game?.BoxArtUrl, StringComparison.Ordinal);

        _twitch.KnowsGames = false;

        Assert.Null(await Client.GetGameAsync(_credentials, name, TestContext.Current.CancellationToken));
    }

    /// <summary>
    /// A token that Twitch does not accept anymore is replaced once
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task RejectedTokenIsReplacedOnce()
    {
        await GetConduitsAsync();

        _twitch.RevokeTokens();

        await GetConduitsAsync();

        Assert.Equal(2, _twitch.CountRequests(TwitchServerStub.TokenRequest));

        _twitch.OnRequest = request => Task.FromResult<HttpStatusCode?>(request.Name == TwitchServerStub.TokenRequest ? null : HttpStatusCode.Unauthorized);

        var exception = await Assert.ThrowsAsync<TwitchApiException>(GetConduitsAsync);

        Assert.Equal(HttpStatusCode.Unauthorized, exception.StatusCode);
        Assert.False(exception.IsTemporary);
        Assert.Equal(3, _twitch.CountRequests(TwitchServerStub.TokenRequest));
    }

    /// <summary>
    /// Rejected credentials are told apart from a temporary failure
    /// </summary>
    /// <param name="status">Status of the token endpoint</param>
    /// <param name="isRejected">Value indicating whether the credentials count as rejected</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(HttpStatusCode.BadRequest, true)]
    [InlineData(HttpStatusCode.Unauthorized, true)]
    [InlineData(HttpStatusCode.Forbidden, true)]
    [InlineData(HttpStatusCode.TooManyRequests, false)]
    [InlineData(HttpStatusCode.InternalServerError, false)]
    public async Task RejectedCredentialsAreRecognized(HttpStatusCode status, bool isRejected)
    {
        _twitch.OnRequest = _ => Task.FromResult<HttpStatusCode?>(status);

        if (isRejected)
        {
            await Assert.ThrowsAsync<TwitchCredentialsRejectedException>(GetConduitsAsync);
        }
        else
        {
            Assert.True((await Assert.ThrowsAsync<TwitchApiException>(GetConduitsAsync)).IsTemporary);
        }
    }

    /// <summary>
    /// A server that does not answer is a temporary failure
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task MissingAnswerIsTemporary()
    {
        // The addresses are read from the running server.
        Assert.NotNull(Client);

        await _twitch.DisposeAsync();

        var exception = await Assert.ThrowsAsync<TwitchApiException>(GetConduitsAsync);

        Assert.Null(exception.StatusCode);
        Assert.True(exception.IsTemporary);
    }

    /// <summary>
    /// A shard that was not updated is a failure, although Twitch answers with a successful status
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ShardErrorIsFailure()
    {
        var conduit = await Client.CreateConduitAsync(_credentials, TestContext.Current.CancellationToken);
        var exception = await Assert.ThrowsAsync<TwitchApiException>(() => Client.AssignSessionAsync(_credentials, conduit.Id, "unknown", TestContext.Current.CancellationToken));

        // The connection logs this message.
        Assert.Contains("websocket transport session does not exist or has already disconnected", exception.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// All pages of the subscriptions are read
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task AllPagesAreRead()
    {
        var conduit = _twitch.AddConduit(TwitchServerStub.ClientId);

        _twitch.PageSize = 2;

        for (var channel = 0; channel < 5; channel++)
        {
            _twitch.AddSubscription(conduit.Id, "stream.online", "1", $"{channel}");
        }

        var subscriptions = await Client.GetSubscriptionsAsync(_credentials, conduit.Id, TestContext.Current.CancellationToken);

        Assert.Equal(_twitch.Subscriptions.Select(subscription => subscription.Id), subscriptions.Select(subscription => subscription.Id));
        Assert.Equal(3, _twitch.CountRequests("GET /helix/eventsub/subscriptions"));
    }

    /// <summary>
    /// More than 100 channels are split into several requests
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task ManyChannelsAreSplit()
    {
        var channels = Enumerable.Range(1, 201).Select(channel => $"{channel}").ToList();

        foreach (var channel in channels)
        {
            _twitch.StartStream(channel, $"stream{channel}");
        }

        var streams = await Client.GetStreamsAsync(_credentials, channels, TestContext.Current.CancellationToken);
        var titles = await Client.GetChannelsAsync(_credentials, channels, TestContext.Current.CancellationToken);

        Assert.Equal(channels, streams.Select(stream => stream.UserId));
        Assert.Equal(channels, titles.Select(title => title.BroadcasterId));
        Assert.Equal(3, _twitch.CountRequests(TwitchServerStub.StreamsRequest));
        Assert.Equal(3, _twitch.CountRequests(TwitchServerStub.ChannelsRequest));
    }

    /// <summary>
    /// A user is found by the login name
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UserIsFoundByLogin()
    {
        _twitch.AddUser("1000", "first", "First");
        _twitch.AddUser("2000", "second", "Second");

        var user = await Client.GetUserAsync(_credentials, "second", TestContext.Current.CancellationToken);

        Assert.NotNull(user);
        Assert.Equal("2000", user.Id);
        Assert.Equal("second", user.Login);
        Assert.Equal("Second", user.DisplayName);
        Assert.Equal("https://example.com/profile.png", user.ProfileImageUrl);
    }

    /// <summary>
    /// Users are found by their IDs, and more than 100 are split into several requests
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Fact]
    public async Task UsersAreFoundById()
    {
        var ids = Enumerable.Range(1, 201).Select(id => $"{id}").ToList();

        foreach (var id in ids)
        {
            _twitch.AddUser(id, $"login{id}", $"Name{id}");
        }

        var users = await Client.GetUsersAsync(_credentials, ids, TestContext.Current.CancellationToken);

        Assert.Equal(ids.Select(id => (id, $"login{id}", $"Name{id}")), users.Select(user => (user.Id, user.Login, user.DisplayName)));
        Assert.Equal(3, _twitch.CountRequests(TwitchServerStub.UsersRequest));
    }

    /// <summary>
    /// There is no user for an unknown login name and for one that Twitch considers malformed
    /// </summary>
    /// <param name="status">Status of the answer, or <see langword="null"/> for an empty list</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    [Theory]
    [InlineData(null)]
    [InlineData(HttpStatusCode.BadRequest)]
    public async Task UnknownLoginHasNoUser(HttpStatusCode? status)
    {
        _twitch.OnRequest = request => Task.FromResult(request.Name == TwitchServerStub.UsersRequest ? status : null);

        Assert.Null(await Client.GetUserAsync(_credentials, "unknown", TestContext.Current.CancellationToken));
        Assert.Equal(1, _twitch.CountRequests(TwitchServerStub.UsersRequest));
    }

    /// <summary>
    /// Sends a request
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task GetConduitsAsync()
    {
        return Client.GetConduitsAsync(_credentials, TestContext.Current.CancellationToken);
    }

    #endregion // Methods

    #region IAsyncLifetime

    /// <inheritdoc/>
    public async ValueTask InitializeAsync()
    {
        _twitch = await TwitchServerStub.StartAsync(_clock);
        _services = new ServiceCollection().AddLogging()
                                           .AddSingleton<TimeProvider>(_clock)
                                           .AddPenguTwitch()
                                           .Configure<TwitchOptions>(_twitch.Configure)
                                           .BuildServiceProvider();
    }

    #endregion // IAsyncLifetime

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        await _services.DisposeAsync();
        await _twitch.DisposeAsync();
    }

    #endregion // IAsyncDisposable
}