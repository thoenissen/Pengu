using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

using Microsoft.Extensions.Options;

namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Calls the Twitch API
/// </summary>
/// <remarks>
/// Every method throws a <see cref="TwitchCredentialsRejectedException"/> when Twitch does not accept the credentials and a
/// <see cref="TwitchApiException"/> for every other failure.
/// </remarks>
public sealed class TwitchApiClient
{
    #region Constants

    /// <summary>
    /// ID of the only shard of the conduit
    /// </summary>
    public const string ShardId = "0";

    /// <summary>
    /// Status of a shard or a subscription that delivers events
    /// </summary>
    public const string EnabledStatus = "enabled";

    /// <summary>
    /// Highest number of channels in one request
    /// </summary>
    private const int ChannelsPerRequest = 100;

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Provides the app access token
    /// </summary>
    private readonly TwitchTokenProvider _tokenProvider;

    /// <summary>
    /// Creates the HTTP clients
    /// </summary>
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Addresses of Twitch
    /// </summary>
    private readonly TwitchOptions _options;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchApiClient"/> class
    /// </summary>
    /// <param name="tokenProvider">Provides the app access token</param>
    /// <param name="httpClientFactory">Creates the HTTP clients</param>
    /// <param name="options">Addresses of Twitch</param>
    public TwitchApiClient(TwitchTokenProvider tokenProvider, IHttpClientFactory httpClientFactory, IOptions<TwitchOptions> options)
    {
        _tokenProvider = tokenProvider;
        _httpClientFactory = httpClientFactory;
        _options = options.Value;
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// Format of the requests, the answers and the events of Twitch
    /// </summary>
    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
                                                               {
                                                                   PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower
                                                               };

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Lists the conduits of the application
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Conduits</returns>
    public async Task<IReadOnlyList<TwitchConduit>> GetConduitsAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        return (await SendAsync<TwitchPage<TwitchConduit>>(credentials, HttpMethod.Get, "eventsub/conduits", null, cancellationToken)).Data;
    }

    /// <summary>
    /// Creates a conduit with one shard
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Created conduit</returns>
    public Task<TwitchConduit> CreateConduitAsync(TwitchCredentials credentials, CancellationToken cancellationToken)
    {
        return CreateAsync<TwitchConduit>(credentials,
                                          "eventsub/conduits",
                                          new
                                          {
                                              ShardCount = 1
                                          },
                                          cancellationToken);
    }

    /// <summary>
    /// Reads the only shard of a conduit
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="conduitId">ID of the conduit</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Shard, or <see langword="null"/> when there is none</returns>
    public async Task<TwitchShard?> GetShardAsync(TwitchCredentials credentials, string conduitId, CancellationToken cancellationToken)
    {
        var page = await SendAsync<TwitchPage<TwitchShard>>(credentials,
                                                            HttpMethod.Get,
                                                            $"eventsub/conduits/shards?conduit_id={Uri.EscapeDataString(conduitId)}",
                                                            null,
                                                            cancellationToken);

        return page.Data.FirstOrDefault(shard => shard.Id == ShardId);
    }

    /// <summary>
    /// Assigns a WebSocket session to the only shard of a conduit
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="conduitId">ID of the conduit</param>
    /// <param name="sessionId">ID of the session</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task AssignSessionAsync(TwitchCredentials credentials, string conduitId, string sessionId, CancellationToken cancellationToken)
    {
        var content = new
                      {
                          ConduitId = conduitId,
                          Shards = new[]
                                   {
                                       new
                                       {
                                           Id = ShardId,
                                           Transport = new
                                                       {
                                                           Method = "websocket",
                                                           SessionId = sessionId
                                                       }
                                       }
                                   }
                      };
        var update = await SendAsync<TwitchShardUpdate>(credentials, HttpMethod.Patch, "eventsub/conduits/shards", content, cancellationToken);

        // The status is also successful when the shard was not updated.
        if (update.Errors is [var error, ..])
        {
            throw new TwitchApiException($"Twitch did not assign the session to the conduit: {error.Message} ({error.Code})", HttpStatusCode.Accepted);
        }
    }

    /// <summary>
    /// Lists all subscriptions of a conduit
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="conduitId">ID of the conduit</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Subscriptions, including the ones that are not enabled</returns>
    public async Task<IReadOnlyList<TwitchSubscription>> GetSubscriptionsAsync(TwitchCredentials credentials, string conduitId, CancellationToken cancellationToken)
    {
        var address = $"eventsub/subscriptions?conduit_id={Uri.EscapeDataString(conduitId)}";
        var subscriptions = new List<TwitchSubscription>();
        string? cursor = null;

        do
        {
            var page = await SendAsync<TwitchPage<TwitchSubscription>>(credentials,
                                                                       HttpMethod.Get,
                                                                       cursor == null ? address : $"{address}&after={Uri.EscapeDataString(cursor)}",
                                                                       null,
                                                                       cancellationToken);

            subscriptions.AddRange(page.Data);
            cursor = page.Pagination?.Cursor;
        }
        while (string.IsNullOrEmpty(cursor) == false);

        return subscriptions;
    }

    /// <summary>
    /// Creates a subscription for a channel
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="conduitId">ID of the conduit</param>
    /// <param name="type">Type of the events</param>
    /// <param name="version">Version of the type</param>
    /// <param name="twitchUserId">User ID of the channel</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Created subscription, or <see langword="null"/> when it exists already</returns>
    public async Task<TwitchSubscription?> CreateSubscriptionAsync(TwitchCredentials credentials, string conduitId, string type, string version, string twitchUserId, CancellationToken cancellationToken)
    {
        var content = new
                      {
                          Type = type,
                          Version = version,
                          Condition = new
                                      {
                                          BroadcasterUserId = twitchUserId
                                      },
                          Transport = new
                                      {
                                          Method = "conduit",
                                          ConduitId = conduitId
                                      }
                      };

        try
        {
            return await CreateAsync<TwitchSubscription>(credentials, "eventsub/subscriptions", content, cancellationToken);
        }
        catch (TwitchApiException exception) when (exception.StatusCode == HttpStatusCode.Conflict)
        {
            return null;
        }
    }

    /// <summary>
    /// Deletes a subscription. One that does not exist anymore is no failure.
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="subscriptionId">ID of the subscription</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public async Task DeleteSubscriptionAsync(TwitchCredentials credentials, string subscriptionId, CancellationToken cancellationToken)
    {
        try
        {
            await SendAsync(credentials, HttpMethod.Delete, $"eventsub/subscriptions?id={Uri.EscapeDataString(subscriptionId)}", null, cancellationToken);
        }
        catch (TwitchApiException exception) when (exception.StatusCode == HttpStatusCode.NotFound)
        {
        }
    }

    /// <summary>
    /// Reads which channels are live
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="twitchUserIds">User IDs of the channels</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Streams that are live</returns>
    public Task<IReadOnlyList<TwitchLiveStream>> GetStreamsAsync(TwitchCredentials credentials, IReadOnlyCollection<string> twitchUserIds, CancellationToken cancellationToken)
    {
        return GetForChannelsAsync<TwitchLiveStream>(credentials, $"streams?first={ChannelsPerRequest}&", "user_id", twitchUserIds, cancellationToken);
    }

    /// <summary>
    /// Reads title and game of channels
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="twitchUserIds">User IDs of the channels</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Channels that exist</returns>
    public Task<IReadOnlyList<TwitchChannel>> GetChannelsAsync(TwitchCredentials credentials, IReadOnlyCollection<string> twitchUserIds, CancellationToken cancellationToken)
    {
        return GetForChannelsAsync<TwitchChannel>(credentials, "channels?", "broadcaster_id", twitchUserIds, cancellationToken);
    }

    /// <summary>
    /// Looks a user up by the login name
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="login">Login name</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>User, or <see langword="null"/> when Twitch does not know the login name</returns>
    public async Task<TwitchUser?> GetUserAsync(TwitchCredentials credentials, string login, CancellationToken cancellationToken)
    {
        try
        {
            var page = await SendAsync<TwitchPage<TwitchUser>>(credentials, HttpMethod.Get, $"users?login={Uri.EscapeDataString(login)}", null, cancellationToken);

            return page.Data.FirstOrDefault();
        }
        catch (TwitchApiException exception) when (exception.StatusCode == HttpStatusCode.BadRequest)
        {
            // Twitch answers with this status when no login name can look like this.
            return null;
        }
    }

    /// <summary>
    /// Reads the current names of users
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="twitchUserIds">User IDs</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Users; the ones that Twitch does not know are missing</returns>
    public Task<IReadOnlyList<TwitchUser>> GetUsersAsync(TwitchCredentials credentials, IReadOnlyCollection<string> twitchUserIds, CancellationToken cancellationToken)
    {
        return GetForChannelsAsync<TwitchUser>(credentials, "users?", "id", twitchUserIds, cancellationToken);
    }

    /// <summary>
    /// Looks a game up by its exact name
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="name">Name</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Game, or <see langword="null"/> when Twitch does not know the name</returns>
    public async Task<TwitchGame?> GetGameAsync(TwitchCredentials credentials, string name, CancellationToken cancellationToken)
    {
        var page = await SendAsync<TwitchPage<TwitchGame>>(credentials, HttpMethod.Get, $"games?name={Uri.EscapeDataString(name)}", null, cancellationToken);

        return page.Data.FirstOrDefault();
    }

    /// <summary>
    /// Creates the exception for an answer that is not successful
    /// </summary>
    /// <param name="method">Method of the request</param>
    /// <param name="path">Path of the request without its parameters</param>
    /// <param name="response">Answer</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Exception</returns>
    private static async Task<TwitchApiException> CreateExceptionAsync(HttpMethod method, string path, HttpResponseMessage response, CancellationToken cancellationToken)
    {
        string? reason = null;

        try
        {
            reason = (await response.Content.ReadFromJsonAsync<TwitchErrorResponse>(JsonOptions, cancellationToken))?.Message;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // A proxy or a failing server does not answer with JSON.
        }

        return new TwitchApiException($"Twitch answered {method} {path} with the status {(int)response.StatusCode}: {reason}", response.StatusCode);
    }

    /// <summary>
    /// Reads the content of a successful answer
    /// </summary>
    /// <typeparam name="TResponse">Type of the content</typeparam>
    /// <param name="statusCode">Status of the answer</param>
    /// <param name="content">Content</param>
    /// <returns>Parsed content</returns>
    private static TResponse Parse<TResponse>(HttpStatusCode statusCode, string content)
    {
        try
        {
            return JsonSerializer.Deserialize<TResponse>(content, JsonOptions)
                       ?? throw new JsonException("The content is empty.");
        }
        catch (JsonException exception)
        {
            throw new TwitchApiException("The answer of Twitch has unknown content.", statusCode, exception);
        }
    }

    /// <summary>
    /// Reads a list for any number of channels
    /// </summary>
    /// <typeparam name="TItem">Type of the entries</typeparam>
    /// <param name="credentials">Credentials</param>
    /// <param name="address">Relative address, to which the parameters of the channels are appended</param>
    /// <param name="parameter">Name of the parameter for a channel</param>
    /// <param name="twitchUserIds">User IDs of the channels</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Entries</returns>
    private async Task<IReadOnlyList<TItem>> GetForChannelsAsync<TItem>(TwitchCredentials credentials, string address, string parameter, IReadOnlyCollection<string> twitchUserIds, CancellationToken cancellationToken)
    {
        var items = new List<TItem>();

        foreach (var chunk in twitchUserIds.Chunk(ChannelsPerRequest))
        {
            var parameters = string.Join('&', chunk.Select(id => $"{parameter}={Uri.EscapeDataString(id)}"));

            items.AddRange((await SendAsync<TwitchPage<TItem>>(credentials, HttpMethod.Get, address + parameters, null, cancellationToken)).Data);
        }

        return items;
    }

    /// <summary>
    /// Creates an object
    /// </summary>
    /// <typeparam name="TItem">Type of the object</typeparam>
    /// <param name="credentials">Credentials</param>
    /// <param name="address">Relative address</param>
    /// <param name="content">Content of the request</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Created object</returns>
    private async Task<TItem> CreateAsync<TItem>(TwitchCredentials credentials, string address, object content, CancellationToken cancellationToken)
    {
        var page = await SendAsync<TwitchPage<TItem>>(credentials, HttpMethod.Post, address, content, cancellationToken);

        return page.Data is [var item, ..]
                   ? item
                   : throw new TwitchApiException($"Twitch answered POST {address} without the created object.", HttpStatusCode.OK);
    }

    /// <summary>
    /// Sends a request and parses the answer
    /// </summary>
    /// <typeparam name="TResponse">Type of the answer</typeparam>
    /// <param name="credentials">Credentials</param>
    /// <param name="method">Method</param>
    /// <param name="address">Relative address</param>
    /// <param name="content">Content, or <see langword="null"/> for none</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Answer</returns>
    private async Task<TResponse> SendAsync<TResponse>(TwitchCredentials credentials, HttpMethod method, string address, object? content, CancellationToken cancellationToken)
    {
        return Parse<TResponse>(HttpStatusCode.OK, await SendAsync(credentials, method, address, content, cancellationToken));
    }

    /// <summary>
    /// Sends a request. When Twitch does not accept the token, the request is repeated once with a new one.
    /// </summary>
    /// <param name="credentials">Credentials</param>
    /// <param name="method">Method</param>
    /// <param name="address">Relative address</param>
    /// <param name="content">Content, or <see langword="null"/> for none</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Content of the answer</returns>
    private async Task<string> SendAsync(TwitchCredentials credentials, HttpMethod method, string address, object? content, CancellationToken cancellationToken)
    {
        var path = address.Split('?')[0];
        var isRepeated = false;

        while (true)
        {
            var token = await _tokenProvider.GetTokenAsync(credentials, cancellationToken);

            try
            {
                using (var client = _httpClientFactory.CreateClient(TwitchTokenProvider.HttpClientName))
                {
                    client.Timeout = _options.RequestTimeout;

                    using (var request = new HttpRequestMessage(method, new Uri(_options.ApiAddress, address)))
                    {
                        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
                        request.Headers.Add("Client-Id", credentials.ClientId);

                        if (content != null)
                        {
                            request.Content = JsonContent.Create(content, options: JsonOptions);
                        }

                        using (var response = await client.SendAsync(request, cancellationToken))
                        {
                            if (response.IsSuccessStatusCode)
                            {
                                return await response.Content.ReadAsStringAsync(cancellationToken);
                            }

                            if (response.StatusCode != HttpStatusCode.Unauthorized || isRepeated)
                            {
                                throw await CreateExceptionAsync(method, path, response, cancellationToken);
                            }
                        }
                    }
                }
            }
            catch (Exception exception) when (exception is HttpRequestException or IOException
                                              || (exception is OperationCanceledException && cancellationToken.IsCancellationRequested == false))
            {
                throw new TwitchApiException($"Twitch did not answer {method} {path}.", null, exception);
            }

            await _tokenProvider.DiscardAsync(token, cancellationToken);

            isRepeated = true;
        }
    }

    #endregion // Methods
}