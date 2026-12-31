using System.Collections.Concurrent;
using System.Net;
using System.Text.Json;

using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Pengu.Features.Twitch;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Replaces the token endpoint, the API and the EventSub WebSocket of Twitch
/// </summary>
/// <remarks>
/// The times it creates come from the clock of the test, the times it waits are real.
/// </remarks>
public sealed class TwitchServerStub : IAsyncDisposable
{
    #region Constants

    /// <summary>
    /// Client ID of the Twitch application
    /// </summary>
    public const string ClientId = "client";

    /// <summary>
    /// Client ID of another Twitch application
    /// </summary>
    public const string OtherClientId = "other-client";

    /// <summary>
    /// Client secret of both applications
    /// </summary>
    public const string ClientSecret = "placeholder-twitch-secret";

    /// <summary>
    /// Beginning of all app access tokens
    /// </summary>
    public const string TokenPrefix = "placeholder-app-token";

    /// <summary>
    /// Name of the request that connects the WebSocket
    /// </summary>
    public const string ConnectRequest = "GET /ws";

    /// <summary>
    /// Name of the request for a token
    /// </summary>
    public const string TokenRequest = "POST /oauth2/token";

    /// <summary>
    /// Name of the request for the live streams
    /// </summary>
    public const string StreamsRequest = "GET /helix/streams";

    /// <summary>
    /// Name of the request for title and game
    /// </summary>
    public const string ChannelsRequest = "GET /helix/channels";

    /// <summary>
    /// Name of the request that looks a user up
    /// </summary>
    public const string UsersRequest = "GET /helix/users";

    /// <summary>
    /// Name of the request that looks a game up
    /// </summary>
    public const string GamesRequest = "GET /helix/games";

    /// <summary>
    /// Beginning of the names of the requests that check a preview image; the name of the file follows
    /// </summary>
    public const string PreviewRequest = "HEAD /previews/";

    /// <summary>
    /// Beginning of the names of the requests that check a box art; the size follows
    /// </summary>
    public const string BoxArtRequest = "HEAD /box-art/";

    /// <summary>
    /// Name of the request that assigns a session
    /// </summary>
    public const string AssignRequest = "PATCH /helix/eventsub/conduits/shards";

    /// <summary>
    /// Name of the request that creates a subscription
    /// </summary>
    public const string SubscribeRequest = "POST /helix/eventsub/subscriptions";

    /// <summary>
    /// Path of the placeholder to which a missing image leads. It always exists, so following the redirect ends with a success.
    /// </summary>
    private const string PlaceholderPath = "/previews/404_preview.jpg";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Protects the state
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Clock
    /// </summary>
    private readonly TimeProvider _clock;

    /// <summary>
    /// Server
    /// </summary>
    private readonly WebApplication _application;

    /// <summary>
    /// Names of the received requests
    /// </summary>
    private readonly ConcurrentQueue<string> _requests = new();

    /// <summary>
    /// Client IDs by their valid token
    /// </summary>
    private readonly Dictionary<string, string> _tokens = [];

    /// <summary>
    /// Conduits
    /// </summary>
    private readonly List<TwitchStubConduit> _conduits = [];

    /// <summary>
    /// Subscriptions
    /// </summary>
    private readonly List<TwitchStubSubscription> _subscriptions = [];

    /// <summary>
    /// Sessions, including the ones that have ended
    /// </summary>
    private readonly List<TwitchStubSession> _sessions = [];

    /// <summary>
    /// Live streams by the user ID of the channel
    /// </summary>
    private readonly Dictionary<string, TwitchStubStream> _streams = [];

    /// <summary>
    /// Title and game by the user ID of the channel
    /// </summary>
    private readonly Dictionary<string, (string Title, string Game)> _channels = [];

    /// <summary>
    /// User ID, display name and address of the profile image by the login name
    /// </summary>
    private readonly Dictionary<string, (string Id, string DisplayName, string ProfileImageAddress)> _users = [];

    /// <summary>
    /// Number of issued tokens
    /// </summary>
    private int _tokenCount;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchServerStub"/> class
    /// </summary>
    /// <param name="clock">Clock</param>
    private TwitchServerStub(TimeProvider clock)
    {
        var builder = WebApplication.CreateSlimBuilder();

        builder.Logging.ClearProviders();
        builder.WebHost.UseUrls("http://127.0.0.1:0");

        _clock = clock;
        _application = builder.Build();
        _application.UseWebSockets(new WebSocketOptions
                                   {
                                       KeepAliveInterval = TimeSpan.Zero
                                   });
        _application.Run(HandleAsync);
    }

    #endregion // Constructor

    #region Properties

    /// <summary>
    /// Keepalive timeout in seconds that the welcome message announces
    /// </summary>
    public int KeepaliveTimeoutSeconds { get; set; } = 300;

    /// <summary>
    /// Time between two keepalive messages, or <see langword="null"/> when only the test sends them
    /// </summary>
    public TimeSpan? KeepaliveInterval { get; set; }

    /// <summary>
    /// Time between two pings, or <see langword="null"/> for none
    /// </summary>
    public TimeSpan? PingInterval { get; set; }

    /// <summary>
    /// Time after which a connection without an answer to a ping ends, or <see langword="null"/> when it stays open
    /// </summary>
    public TimeSpan? PingTimeout { get; set; }

    /// <summary>
    /// Value indicating whether the welcome message is sent
    /// </summary>
    public bool SendsWelcome { get; set; } = true;

    /// <summary>
    /// Time after which a session without an assignment is closed
    /// </summary>
    public TimeSpan UnusedTimeout { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Value indicating whether new WebSocket connections are refused
    /// </summary>
    public bool RefusesConnections { get; set; }

    /// <summary>
    /// Value indicating whether sessions cannot be assigned
    /// </summary>
    public bool RefusesAssignments { get; set; }

    /// <summary>
    /// Value indicating whether the conduits are missing in their list
    /// </summary>
    public bool HidesConduits { get; set; }

    /// <summary>
    /// Seconds after which a token expires
    /// </summary>
    public int TokenLifetimeSeconds { get; set; } = 5000000;

    /// <summary>
    /// Value indicating whether every game is known; otherwise none is
    /// </summary>
    public bool KnowsGames { get; set; } = true;

    /// <summary>
    /// Value indicating whether every game has a box art
    /// </summary>
    public bool HasBoxArt { get; set; } = true;

    /// <summary>
    /// Value indicating whether every channel has a preview image
    /// </summary>
    public bool HasPreview { get; set; } = true;

    /// <summary>
    /// Entries on a page of the subscriptions
    /// </summary>
    public int PageSize { get; set; } = 100;

    /// <summary>
    /// Called for every request before it is answered; a returned status replaces the answer
    /// </summary>
    public Func<TwitchStubRequest, Task<HttpStatusCode?>>? OnRequest { get; set; }

    /// <summary>
    /// Called when a new session is about to receive its welcome message
    /// </summary>
    public Action? OnWelcome { get; set; }

    /// <summary>
    /// Shard that is returned instead of the current one, or <see langword="null"/> for the current one
    /// </summary>
    public TwitchStubConduit? OutdatedShard { get; set; }

    /// <summary>
    /// Streams that are returned instead of the current ones, or <see langword="null"/> for the current ones
    /// </summary>
    public IReadOnlyDictionary<string, TwitchStubStream>? OutdatedStreams { get; set; }

    /// <summary>
    /// Names of the received requests in their order
    /// </summary>
    public IReadOnlyList<string> Requests => [.. _requests];

    /// <summary>
    /// Conduits
    /// </summary>
    public IReadOnlyList<TwitchStubConduit> Conduits => Read(() => _conduits.ToList());

    /// <summary>
    /// Subscriptions
    /// </summary>
    public IReadOnlyList<TwitchStubSubscription> Subscriptions => Read(() => _subscriptions.ToList());

    /// <summary>
    /// Sessions, including the ones that have ended
    /// </summary>
    public IReadOnlyList<TwitchStubSession> Sessions => Read(() => _sessions.ToList());

    /// <summary>
    /// Live streams by the user ID of the channel
    /// </summary>
    public IReadOnlyDictionary<string, TwitchStubStream> Streams => Read(() => _streams.ToDictionary());

    /// <summary>
    /// Address of the server
    /// </summary>
    private Uri Address => new(_application.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());

    /// <summary>
    /// Address of the WebSocket
    /// </summary>
    private Uri WebSocketAddress => new UriBuilder(Address)
                                    {
                                        Scheme = "ws",
                                        Path = "/ws"
                                    }.Uri;

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Starts a server on a free port
    /// </summary>
    /// <param name="clock">Clock</param>
    /// <returns>Server</returns>
    public static async Task<TwitchServerStub> StartAsync(TimeProvider clock)
    {
        var stub = new TwitchServerStub(clock);

        await stub._application.StartAsync(TestContext.Current.CancellationToken);

        return stub;
    }

    /// <summary>
    /// Writes an exception and the current state of the server to the output of the test
    /// </summary>
    /// <param name="occasion">What failed</param>
    /// <param name="exception">Exception</param>
    public void Report(string occasion, Exception exception)
    {
        TestContext.Current.TestOutputHelper?.WriteLine($"""
                                                         {occasion} failed: {exception}
                                                         State of the Twitch stub after the failure:
                                                         {Describe()}
                                                         """);
    }

    /// <summary>
    /// Leads the application to this server
    /// </summary>
    /// <param name="options">Options of the application</param>
    public void Configure(TwitchOptions options)
    {
        options.TokenAddress = new Uri(Address, "/oauth2/token");
        options.ApiAddress = new Uri(Address, "/helix/");
        options.EventSubAddress = WebSocketAddress;
        options.PreviewAddress = new Uri(Address, "/previews/");
    }

    /// <summary>
    /// Counts the received requests with a name
    /// </summary>
    /// <param name="name">Name</param>
    /// <returns>Number of requests</returns>
    public int CountRequests(string name)
    {
        return _requests.Count(request => request == name);
    }

    /// <summary>
    /// Makes all issued tokens invalid
    /// </summary>
    public void RevokeTokens()
    {
        lock (_lock)
        {
            _tokens.Clear();
        }
    }

    /// <summary>
    /// Sets title and game of a channel without sending an event
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="title">Title</param>
    /// <param name="game">Name of the game</param>
    public void SetChannel(string channel, string title, string game)
    {
        lock (_lock)
        {
            _channels[channel] = (title, game);
        }
    }

    /// <summary>
    /// Adds a user, or renames the one with the same ID
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="login">Login name</param>
    /// <param name="displayName">Display name</param>
    /// <param name="profileImageAddress">Address of the profile image</param>
    public void AddUser(string id, string login, string displayName, string profileImageAddress = "https://example.com/profile.png")
    {
        lock (_lock)
        {
            foreach (var previousLogin in _users.Where(user => user.Value.Id == id).Select(user => user.Key).ToList())
            {
                _users.Remove(previousLogin);
            }

            _users[login] = (id, displayName, profileImageAddress);
        }
    }

    /// <summary>
    /// Starts a stream without sending an event
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="streamId">ID of the stream</param>
    /// <param name="startedAt">Start, or <see langword="null"/> for the current time</param>
    public void StartStream(string channel, string streamId, DateTimeOffset? startedAt = null)
    {
        lock (_lock)
        {
            _streams[channel] = new TwitchStubStream
                                {
                                    Id = streamId,
                                    StartedAt = startedAt ?? _clock.GetUtcNow()
                                };
            _channels.TryAdd(channel, ("Title", "Game"));
        }
    }

    /// <summary>
    /// Ends a stream without sending an event
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    public void EndStream(string channel)
    {
        lock (_lock)
        {
            _streams.Remove(channel);
        }
    }

    /// <summary>
    /// Deletes all conduits with their subscriptions without a message
    /// </summary>
    public void DeleteConduits()
    {
        lock (_lock)
        {
            _conduits.Clear();
            _subscriptions.Clear();
        }
    }

    /// <summary>
    /// Adds a conduit
    /// </summary>
    /// <param name="clientId">Client ID of the owner</param>
    /// <returns>Conduit</returns>
    public TwitchStubConduit AddConduit(string clientId)
    {
        var conduit = new TwitchStubConduit
                      {
                          Id = $"{Guid.NewGuid()}",
                          ClientId = clientId
                      };

        lock (_lock)
        {
            _conduits.Add(conduit);
        }

        return conduit;
    }

    /// <summary>
    /// Adds a subscription
    /// </summary>
    /// <param name="conduitId">ID of the conduit</param>
    /// <param name="type">Type of the events</param>
    /// <param name="version">Version of the type</param>
    /// <param name="channel">User ID of the channel</param>
    /// <returns>Subscription</returns>
    public TwitchStubSubscription AddSubscription(string conduitId, string type, string version, string channel)
    {
        var subscription = new TwitchStubSubscription
                           {
                               ConduitId = conduitId,
                               Type = type,
                               Version = version,
                               Channel = channel,
                               CreatedAt = _clock.GetUtcNow()
                           };

        lock (_lock)
        {
            _subscriptions.Add(subscription);
        }

        return subscription;
    }

    /// <summary>
    /// Deletes subscriptions without a message
    /// </summary>
    /// <param name="type">Type of the events</param>
    public void DeleteSubscriptions(string type)
    {
        lock (_lock)
        {
            _subscriptions.RemoveAll(subscription => subscription.Type == type);
        }
    }

    /// <summary>
    /// Sends an event to the assigned session
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="type">Type of the event</param>
    /// <param name="content">Event</param>
    /// <param name="messageId">ID of the message, or <see langword="null"/> for a new one</param>
    /// <returns><see langword="false"/> when Twitch would drop the event, because there is no subscription or no session</returns>
    public async Task<bool> PublishAsync(string channel, string type, object content, string? messageId = null)
    {
        TwitchStubSession? session;

        lock (_lock)
        {
            var subscription = _subscriptions.Find(entry => entry.Channel == channel && entry.Type == type && entry.Status == "enabled");
            var conduit = _conduits.Find(entry => entry.Id == subscription?.ConduitId && entry.ShardStatus == "enabled");

            session = _sessions.Find(entry => entry.Id == conduit?.SessionId && entry.HasEnded == false);
        }

        if (session == null)
        {
            return false;
        }

        await session.SendAsync(TwitchMessages.CreateNotification(type, _clock.GetUtcNow(), content, messageId));

        return true;
    }

    /// <summary>
    /// Asks the client of a session to connect again
    /// </summary>
    /// <param name="session">Session</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    public Task RequestReconnectAsync(TwitchStubSession session)
    {
        return session.SendAsync(TwitchMessages.CreateReconnect(session.Id, new Uri($"{WebSocketAddress}?reconnect={session.Id}")));
    }

    /// <summary>
    /// Answers with JSON
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="status">Status</param>
    /// <param name="content">Content</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static Task AnswerAsync(HttpContext context, HttpStatusCode status, object content)
    {
        context.Response.StatusCode = (int)status;

        return context.Response.WriteAsJsonAsync(content);
    }

    /// <summary>
    /// Answers with a list
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="status">Status</param>
    /// <param name="data">Entries</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static Task AnswerListAsync(HttpContext context, HttpStatusCode status, params object[] data)
    {
        return AnswerAsync(context,
                           status,
                           new
                           {
                               data,
                               pagination = new
                                            {
                                            }
                           });
    }

    /// <summary>
    /// Answers with an error
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="status">Status</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private static Task AnswerErrorAsync(HttpContext context, HttpStatusCode status)
    {
        return AnswerAsync(context,
                           status,
                           new
                           {
                               error = $"{status}",
                               status = (int)status,
                               message = $"stub answered {status}"
                           });
    }

    /// <summary>
    /// Answers the check of an image like the image server of Twitch, which redirects to a placeholder when there is none
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="exists">Value indicating whether the image exists</param>
    private static void AnswerImage(HttpContext context, bool exists)
    {
        if (exists)
        {
            context.Response.StatusCode = (int)HttpStatusCode.OK;
        }
        else
        {
            context.Response.Redirect(PlaceholderPath);
        }
    }

    /// <summary>
    /// Describes a conduit like Twitch
    /// </summary>
    /// <param name="conduit">Conduit</param>
    /// <returns>Description</returns>
    private static object Describe(TwitchStubConduit conduit)
    {
        return new
               {
                   id = conduit.Id,
                   shard_count = 1
               };
    }

    /// <summary>
    /// Describes a subscription like Twitch
    /// </summary>
    /// <param name="subscription">Subscription</param>
    /// <returns>Description</returns>
    private static object Describe(TwitchStubSubscription subscription)
    {
        return new
               {
                   id = subscription.Id,
                   status = subscription.Status,
                   type = subscription.Type,
                   version = subscription.Version,
                   condition = new
                               {
                                   broadcaster_user_id = subscription.Channel
                               },
                   transport = new
                               {
                                   method = "conduit",
                                   conduit_id = subscription.ConduitId
                               },
                   created_at = subscription.CreatedAt,
                   cost = 0
               };
    }

    /// <summary>
    /// Reads the state
    /// </summary>
    /// <typeparam name="TValue">Type of the value</typeparam>
    /// <param name="reader">Reads the value</param>
    /// <returns>Value</returns>
    private TValue Read<TValue>(Func<TValue> reader)
    {
        lock (_lock)
        {
            return reader();
        }
    }

    /// <summary>
    /// Handles a request
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task HandleAsync(HttpContext context)
    {
        var request = new TwitchStubRequest
                      {
                          Name = $"{context.Request.Method} {context.Request.Path}",
                          Query = context.Request.Query
                      };

        _requests.Enqueue(request.Name);

        if (OnRequest != null && await OnRequest(request) is { } status)
        {
            await AnswerErrorAsync(context, status);

            return;
        }

        if (request.Name == ConnectRequest)
        {
            await RunSessionAsync(context);
        }
        else if (request.Name == TokenRequest)
        {
            await CreateTokenAsync(context);
        }
        else if (request.Name.StartsWith(PreviewRequest, StringComparison.Ordinal))
        {
            AnswerImage(context, HasPreview || context.Request.Path == PlaceholderPath);
        }
        else if (request.Name.StartsWith(BoxArtRequest, StringComparison.Ordinal))
        {
            AnswerImage(context, HasBoxArt);
        }
        else if (Read(() => _tokens.GetValueOrDefault($"{context.Request.Headers.Authorization}".Replace("Bearer ", string.Empty, StringComparison.Ordinal))) is { } clientId
                 && clientId == context.Request.Headers["Client-Id"])
        {
            await HandleApiAsync(context, request, clientId);
        }
        else
        {
            await AnswerErrorAsync(context, HttpStatusCode.Unauthorized);
        }
    }

    /// <summary>
    /// Handles a request to the API
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <param name="request">Request</param>
    /// <param name="clientId">Client ID of the token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task HandleApiAsync(HttpContext context, TwitchStubRequest request, string clientId)
    {
        return request.Name switch
               {
                   "GET /helix/eventsub/conduits" => AnswerListAsync(context, HttpStatusCode.OK, [.. Conduits.Where(conduit => conduit.ClientId == clientId && HidesConduits == false).Select(Describe)]),
                   "POST /helix/eventsub/conduits" => AnswerListAsync(context, HttpStatusCode.OK, Describe(AddConduit(clientId))),
                   "GET /helix/eventsub/conduits/shards" => ListShardsAsync(context),
                   AssignRequest => AssignAsync(context),
                   "GET /helix/eventsub/subscriptions" => ListSubscriptionsAsync(context),
                   SubscribeRequest => SubscribeAsync(context),
                   "DELETE /helix/eventsub/subscriptions" => UnsubscribeAsync(context),
                   StreamsRequest => ListStreamsAsync(context),
                   ChannelsRequest => ListChannelsAsync(context),
                   UsersRequest => ListUsersAsync(context),
                   GamesRequest => ListGamesAsync(context),
                   _ => AnswerErrorAsync(context, HttpStatusCode.NotFound)
               };
    }

    /// <summary>
    /// Issues a token
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CreateTokenAsync(HttpContext context)
    {
        var form = await context.Request.ReadFormAsync();
        var clientId = $"{form["client_id"]}";

        if (clientId is not (ClientId or OtherClientId) || form["grant_type"] != "client_credentials")
        {
            await AnswerErrorAsync(context, HttpStatusCode.BadRequest);

            return;
        }

        if (form["client_secret"] != ClientSecret)
        {
            await AnswerErrorAsync(context, HttpStatusCode.Forbidden);

            return;
        }

        var token = $"{TokenPrefix}-{Interlocked.Increment(ref _tokenCount)}";

        lock (_lock)
        {
            _tokens.Add(token, clientId);
        }

        await AnswerAsync(context,
                          HttpStatusCode.OK,
                          new
                          {
                              access_token = token,
                              expires_in = TokenLifetimeSeconds,
                              token_type = "bearer"
                          });
    }

    /// <summary>
    /// Lists the shard of a conduit
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task ListShardsAsync(HttpContext context)
    {
        var conduit = Conduits.FirstOrDefault(entry => entry.Id == context.Request.Query["conduit_id"]);

        if (conduit == null)
        {
            return AnswerErrorAsync(context, HttpStatusCode.NotFound);
        }

        conduit = OutdatedShard ?? conduit;

        return AnswerListAsync(context,
                               HttpStatusCode.OK,
                               new
                               {
                                   id = "0",
                                   status = conduit.ShardStatus,
                                   transport = new
                                               {
                                                   method = "websocket",
                                                   session_id = conduit.SessionId
                                               }
                               });
    }

    /// <summary>
    /// Assigns a session to a conduit
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task AssignAsync(HttpContext context)
    {
        var content = await context.Request.ReadFromJsonAsync<JsonElement>();
        var shard = content.GetProperty("shards")[0];
        var transport = shard.GetProperty("transport");
        var sessionId = transport.GetProperty("session_id").GetString();
        bool? isAssigned = null;

        Assert.Equal("0", shard.GetProperty("id").GetString());
        Assert.Equal("websocket", transport.GetProperty("method").GetString());

        lock (_lock)
        {
            if (_conduits.Find(entry => entry.Id == content.GetProperty("conduit_id").GetString()) is { } conduit)
            {
                var session = _sessions.Find(entry => entry.Id == sessionId && entry.HasEnded == false);

                isAssigned = session != null && RefusesAssignments == false;

                if (isAssigned == true)
                {
                    session!.IsAssigned = true;
                    conduit.SessionId = sessionId;
                    conduit.ShardStatus = "enabled";
                }
            }
        }

        if (isAssigned == null)
        {
            await AnswerErrorAsync(context, HttpStatusCode.NotFound);
        }
        else
        {
            // Twitch answers with the same status when the shard was not updated.
            await AnswerAsync(context,
                              HttpStatusCode.Accepted,
                              new
                              {
                                  data = Array.Empty<object>(),
                                  errors = isAssigned.Value
                                               ? Array.Empty<object>()
                                               : [
                                                     new
                                                     {
                                                         id = "0",
                                                         message = "websocket transport session does not exist or has already disconnected",
                                                         code = "invalid_parameter"
                                                     }
                                                 ]
                              });
        }
    }

    /// <summary>
    /// Lists the subscriptions of a conduit
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task ListSubscriptionsAsync(HttpContext context)
    {
        var conduitId = $"{context.Request.Query["conduit_id"]}";

        if (Conduits.Any(conduit => conduit.Id == conduitId) == false)
        {
            return AnswerErrorAsync(context, HttpStatusCode.NotFound);
        }

        var subscriptions = Subscriptions.Where(subscription => subscription.ConduitId == conduitId)
                                         .ToList();
        var offset = int.TryParse(context.Request.Query["after"], out var position) ? position : 0;
        var next = offset + PageSize;

        return AnswerAsync(context,
                           HttpStatusCode.OK,
                           new
                           {
                               data = subscriptions.Skip(offset).Take(PageSize).Select(Describe),
                               pagination = next < subscriptions.Count
                                                ? new
                                                  {
                                                      cursor = $"{next}"
                                                  }
                                                : (object)new
                                                          {
                                                          }
                           });
    }

    /// <summary>
    /// Creates a subscription
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SubscribeAsync(HttpContext context)
    {
        var content = await context.Request.ReadFromJsonAsync<JsonElement>();
        var type = content.GetProperty("type").GetString()!;
        var version = content.GetProperty("version").GetString()!;
        var channel = content.GetProperty("condition").GetProperty("broadcaster_user_id").GetString()!;
        var conduitId = content.GetProperty("transport").GetProperty("conduit_id").GetString()!;

        if (Conduits.Any(conduit => conduit.Id == conduitId) == false)
        {
            await AnswerErrorAsync(context, HttpStatusCode.NotFound);
        }
        else if (Subscriptions.Any(entry => entry.ConduitId == conduitId && entry.Type == type && entry.Channel == channel && entry.Status == "enabled"))
        {
            await AnswerErrorAsync(context, HttpStatusCode.Conflict);
        }
        else
        {
            await AnswerListAsync(context, HttpStatusCode.Accepted, Describe(AddSubscription(conduitId, type, version, channel)));
        }
    }

    /// <summary>
    /// Deletes a subscription
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task UnsubscribeAsync(HttpContext context)
    {
        var count = Read(() => _subscriptions.RemoveAll(subscription => subscription.Id == context.Request.Query["id"]));

        if (count == 0)
        {
            await AnswerErrorAsync(context, HttpStatusCode.NotFound);
        }
        else
        {
            context.Response.StatusCode = (int)HttpStatusCode.NoContent;
        }
    }

    /// <summary>
    /// Lists the live streams
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task ListStreamsAsync(HttpContext context)
    {
        var channels = context.Request.Query["user_id"];
        var streams = OutdatedStreams ?? Streams;

        return channels.Count > 100
                   ? AnswerErrorAsync(context, HttpStatusCode.BadRequest)
                   : AnswerListAsync(context,
                                     HttpStatusCode.OK,
                                     [
                                         .. streams.Where(stream => channels.Contains(stream.Key))
                                                   .Take(int.Parse(context.Request.Query["first"]!))
                                                   .Select(stream => new
                                                                     {
                                                                         id = stream.Value.Id,
                                                                         user_id = stream.Key,
                                                                         type = "live",
                                                                         started_at = stream.Value.StartedAt,
                                                                         title = "title of the other endpoint"
                                                                     })
                                     ]);
    }

    /// <summary>
    /// Lists title and game of channels
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task ListChannelsAsync(HttpContext context)
    {
        var channels = context.Request.Query["broadcaster_id"];

        return channels.Count is 0 or > 100
                   ? AnswerErrorAsync(context, HttpStatusCode.BadRequest)
                   : AnswerListAsync(context,
                                     HttpStatusCode.OK,
                                     [
                                         .. Read(() => _channels.ToList()).Where(channel => channels.Contains(channel.Key))
                                                                          .Select(channel => new
                                                                                             {
                                                                                                 broadcaster_id = channel.Key,
                                                                                                 title = channel.Value.Title,
                                                                                                 game_name = channel.Value.Game
                                                                                             })
                                     ]);
    }

    /// <summary>
    /// Lists users by their login name or their ID
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task ListUsersAsync(HttpContext context)
    {
        var logins = context.Request.Query["login"];
        var ids = context.Request.Query["id"];

        return logins.Count + ids.Count is 0 or > 100
                   ? AnswerErrorAsync(context, HttpStatusCode.BadRequest)
                   : AnswerListAsync(context,
                                     HttpStatusCode.OK,
                                     [
                                         .. Read(() => _users.ToList()).Where(user => logins.Contains(user.Key) || ids.Contains(user.Value.Id))
                                                                       .Select(user => new
                                                                                       {
                                                                                           id = user.Value.Id,
                                                                                           login = user.Key,
                                                                                           display_name = user.Value.DisplayName,
                                                                                           profile_image_url = user.Value.ProfileImageAddress
                                                                                       })
                                     ]);
    }

    /// <summary>
    /// Lists games by their name
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task ListGamesAsync(HttpContext context)
    {
        return AnswerListAsync(context,
                               HttpStatusCode.OK,
                               [
                                   .. context.Request.Query["name"]
                                                     .Where(_ => KnowsGames)
                                                     .Select(name => new
                                                                     {
                                                                         id = "1",
                                                                         name,
                                                                         box_art_url = new Uri(Address, "/box-art/").AbsoluteUri + "{width}x{height}.jpg"
                                                                     })
                               ]);
    }

    /// <summary>
    /// Describes the received requests and the sessions for the output of a failed test
    /// </summary>
    /// <returns>Description</returns>
    private string Describe()
    {
        return string.Join(Environment.NewLine,
                           [
                               $"Requests: {string.Join(", ", Requests)}",
                               .. Sessions.Select(session => session.Describe())
                           ]);
    }

    /// <summary>
    /// Runs a WebSocket session until it ends
    /// </summary>
    /// <param name="context">Context of the request</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task RunSessionAsync(HttpContext context)
    {
        if (RefusesConnections)
        {
            await AnswerErrorAsync(context, HttpStatusCode.ServiceUnavailable);

            return;
        }

        using (var socket = await context.WebSockets.AcceptWebSocketAsync(new WebSocketAcceptContext
                                                                          {
                                                                              KeepAliveInterval = PingInterval ?? TimeSpan.Zero,
                                                                              KeepAliveTimeout = PingTimeout ?? Timeout.InfiniteTimeSpan
                                                                          }))
        {
            // The context must not be used once the request ends, which can happen at the same time as the abort. The feature stays usable.
            var lifetime = context.Features.GetRequiredFeature<IHttpRequestLifetimeFeature>();
            var session = new TwitchStubSession(socket, lifetime.Abort);

            OnWelcome?.Invoke();

            lock (_lock)
            {
                _sessions.Add(session);
            }

            var reading = session.ReadAsync();

            using (var cancellation = new CancellationTokenSource())
            {
                var supervision = SuperviseAsync(session, cancellation.Token);

                await reading;
                await cancellation.CancelAsync();
                await supervision;
            }

            lock (_lock)
            {
                session.HasEnded = true;

                foreach (var conduit in _conduits.Where(conduit => conduit.SessionId == session.Id))
                {
                    conduit.ShardStatus = "websocket_disconnected";
                }
            }
        }
    }

    /// <summary>
    /// Sends the welcome message and the keepalives, and closes the session when it is not used in time
    /// </summary>
    /// <param name="session">Session</param>
    /// <param name="cancellationToken">Cancelled when the session has ended</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task SuperviseAsync(TwitchStubSession session, CancellationToken cancellationToken)
    {
        try
        {
            if (SendsWelcome == false)
            {
                return;
            }

            await session.SendAsync(TwitchMessages.CreateWelcome(session.Id, KeepaliveTimeoutSeconds));

            var closing = CloseUnusedAsync(session, cancellationToken);

            while (KeepaliveInterval is { } interval)
            {
                await Task.Delay(interval, cancellationToken);
                await session.SendAsync(TwitchMessages.CreateKeepalive());
            }

            await closing;
        }
        catch (Exception exception) when (exception is OperationCanceledException or System.Net.WebSockets.WebSocketException or IOException)
        {
            // The session has ended.
        }
    }

    /// <summary>
    /// Closes a session that is not assigned in time
    /// </summary>
    /// <param name="session">Session</param>
    /// <param name="cancellationToken">Cancelled when the session has ended</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task CloseUnusedAsync(TwitchStubSession session, CancellationToken cancellationToken)
    {
        await Task.Delay(UnusedTimeout, cancellationToken);

        if (session.IsAssigned == false)
        {
            await session.CloseAsync(4003, "connection unused");
        }
    }

    #endregion // Methods

    #region IAsyncDisposable

    /// <inheritdoc/>
    public async ValueTask DisposeAsync()
    {
        var state = Describe();

        try
        {
            foreach (var session in Sessions.Where(session => session.HasEnded == false))
            {
                session.Drop();
            }

            await _application.DisposeAsync();
        }
        catch (Exception exception)
        {
            Report("Disposing the Twitch stub", exception);
            TestContext.Current.TestOutputHelper?.WriteLine($"""
                                                             State of the Twitch stub before it was disposed:
                                                             {state}
                                                             """);

            throw;
        }
    }

    #endregion // IAsyncDisposable
}