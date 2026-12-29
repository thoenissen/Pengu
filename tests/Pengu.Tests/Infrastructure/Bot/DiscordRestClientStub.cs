using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;

using Discord;
using Discord.Net.Rest;
using Discord.WebSocket;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Replaces the REST API of Discord below the real client. It knows one server with an owner, a member with an
/// administrator role, one with a role that only has <i>Manage Server</i> and one without roles.
/// </summary>
public sealed class DiscordRestClientStub : IRestClient
{
    #region Constants

    /// <summary>
    /// ID of the application
    /// </summary>
    public const ulong ApplicationId = 700000000000000001;

    /// <summary>
    /// ID of the only server that the bot is a member of
    /// </summary>
    public const ulong ServerId = 700000000000000002;

    /// <summary>
    /// ID of the owner of the server, who has no role
    /// </summary>
    public const ulong OwnerId = 700000000000000011;

    /// <summary>
    /// ID of the member with the administrator role
    /// </summary>
    public const ulong AdministratorId = 700000000000000012;

    /// <summary>
    /// ID of the member with the role that only has <i>Manage Server</i>
    /// </summary>
    public const ulong ManagerId = 700000000000000013;

    /// <summary>
    /// ID of the member without roles
    /// </summary>
    public const ulong MemberId = 700000000000000014;

    /// <summary>
    /// ID of a user who is not a member of the server
    /// </summary>
    public const ulong StrangerId = 700000000000000015;

    /// <summary>
    /// ID of the role with the <i>Administrator</i> permission
    /// </summary>
    private const ulong AdministratorRoleId = 700000000000000021;

    /// <summary>
    /// ID of the role with the <i>Manage Server</i> permission
    /// </summary>
    private const ulong ManagerRoleId = 700000000000000022;

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Received requests
    /// </summary>
    private readonly ConcurrentQueue<DiscordRequest> _requests = new();

    /// <summary>
    /// Role of every member; 0 stands for none
    /// </summary>
    private readonly ConcurrentDictionary<ulong, ulong> _roles = new(new Dictionary<ulong, ulong>
                                                                     {
                                                                         [OwnerId] = 0,
                                                                         [AdministratorId] = AdministratorRoleId,
                                                                         [ManagerId] = ManagerRoleId,
                                                                         [MemberId] = 0
                                                                     });

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Received requests in their order
    /// </summary>
    public IReadOnlyList<DiscordRequest> Requests => [.. _requests];

    /// <summary>
    /// Status with which every request fails, or <see langword="null"/> when requests are answered
    /// </summary>
    public HttpStatusCode? FailureStatus { get; set; }

    /// <summary>
    /// Value indicating whether requests are accepted but never answered
    /// </summary>
    public bool IsUnresponsive { get; set; }

    /// <summary>
    /// Task for which every answer waits
    /// </summary>
    public Task Gate { get; set; } = Task.CompletedTask;

    /// <summary>
    /// Permissions of everybody on the server
    /// </summary>
    public GuildPermission EveryonePermissions { get; set; } = GuildPermission.ViewChannel;

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates a real client that uses this stub and is logged in, but not connected to the gateway
    /// </summary>
    /// <returns>Client</returns>
    public async Task<DiscordSocketClient> CreateClientAsync()
    {
        var client = new DiscordSocketClient(new DiscordSocketConfig
                                             {
                                                 RestClientProvider = _ => this
                                             });

        await client.LoginAsync(TokenType.Bot, "token");

        return client;
    }

    /// <summary>
    /// Takes the role from a member
    /// </summary>
    /// <param name="userId">ID of the member</param>
    public void RemoveRole(ulong userId)
    {
        _roles[userId] = 0;
    }

    /// <summary>
    /// Counts the requests that read a member
    /// </summary>
    /// <returns>Number of requests</returns>
    public int CountMemberRequests()
    {
        return _requests.Count(request => request.Endpoint.Contains("/members/", StringComparison.Ordinal));
    }

    /// <summary>
    /// Waits until a request was received
    /// </summary>
    /// <param name="predicate">Condition for the request</param>
    /// <returns>First matching request</returns>
    public async Task<DiscordRequest> WaitForRequestAsync(Func<DiscordRequest, bool> predicate)
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            timeout.CancelAfter(TimeSpan.FromSeconds(30));

            while (true)
            {
                if (_requests.FirstOrDefault(predicate) is { } request)
                {
                    return request;
                }

                await Task.Delay(20, timeout.Token);
            }
        }
    }

    /// <summary>
    /// Creates the JSON of a user
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <returns>JSON</returns>
    internal static string CreateUser(ulong userId)
    {
        return $$"""{"id":"{{userId}}","username":"user-{{userId}}","discriminator":"0","avatar":null}""";
    }

    /// <summary>
    /// Creates the JSON of a role
    /// </summary>
    /// <param name="roleId">ID of the role</param>
    /// <param name="permissions">Permissions of the role</param>
    /// <returns>JSON</returns>
    private static string CreateRole(ulong roleId, GuildPermission permissions)
    {
        return $$"""{"id":"{{roleId}}","name":"role","color":0,"colors":{"primary_color":0},"hoist":false,"mentionable":false,"position":0,"permissions":"{{(ulong)permissions}}","managed":false,"flags":0}""";
    }

    /// <summary>
    /// Creates the JSON of the server
    /// </summary>
    /// <returns>JSON</returns>
    private string CreateServer()
    {
        // The role for everybody has the ID of the server.
        var roles = string.Join(',',
                                CreateRole(ServerId, EveryonePermissions),
                                CreateRole(AdministratorRoleId, GuildPermission.Administrator),
                                CreateRole(ManagerRoleId, GuildPermission.ManageGuild));

        return $$"""{"id":"{{ServerId}}","name":"server","owner_id":"{{OwnerId}}","afk_timeout":0,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"roles":[{{roles}}],"emojis":[],"features":[],"mfa_level":0,"premium_tier":0,"system_channel_flags":0,"preferred_locale":"en-US","nsfw_level":0,"stickers":[]}""";
    }

    /// <summary>
    /// Creates the JSON of a member
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <returns>JSON, or <see langword="null"/> when the user is not a member</returns>
    private string? CreateMember(string userId)
    {
        var id = ulong.Parse(userId, CultureInfo.InvariantCulture);

        if (_roles.TryGetValue(id, out var roleId) == false)
        {
            return null;
        }

        var roles = roleId == 0
                        ? string.Empty
                        : $"\"{roleId}\"";

        return $$"""{"user":{{CreateUser(id)}},"roles":[{{roles}}],"joined_at":"2024-01-01T00:00:00+00:00","deaf":false,"mute":false,"flags":0}""";
    }

    /// <summary>
    /// Creates the answer to a request
    /// </summary>
    /// <param name="request">Request</param>
    /// <returns>JSON, or <see langword="null"/> when the resource does not exist</returns>
    private string? CreateAnswer(DiscordRequest request)
    {
        var path = request.Endpoint.Split('?')[0].Split('/');

        return path switch
               {
                   ["gateway", "bot"] => """{"url":"wss://gateway.example.com","shards":1,"session_start_limit":{"total":1000,"remaining":1000,"reset_after":0,"max_concurrency":1}}""",
                   ["users", "@me"] => CreateUser(ApplicationId),
                   ["oauth2", "applications", "@me"] => $$"""{"id":"{{ApplicationId}}","name":"Pengu","icon":null,"description":"","verify_key":"","hook":false,"is_monetized":false}""",
                   ["guilds", var serverId] when serverId == $"{ServerId}" => CreateServer(),
                   ["guilds", var serverId, "members", var userId] when serverId == $"{ServerId}" => CreateMember(userId),
                   ["applications", _, .., "commands"] => "[]",
                   ["interactions", _, _, "callback"] => string.Empty,
                   _ => null
               };
    }

    /// <summary>
    /// Answers a request
    /// </summary>
    /// <param name="request">Request</param>
    /// <param name="cancellationToken">Cancellation token of the request</param>
    /// <returns>Answer</returns>
    private async Task<RestResponse> AnswerAsync(DiscordRequest request, CancellationToken cancellationToken)
    {
        _requests.Enqueue(request);

        await Gate.WaitAsync(cancellationToken);

        if (IsUnresponsive)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }

        var answer = FailureStatus == null
                         ? CreateAnswer(request)
                         : "{}";
        var status = FailureStatus ?? (answer == null ? HttpStatusCode.NotFound : HttpStatusCode.OK);

        return new RestResponse(status,
                                new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase),
                                new MemoryStream(Encoding.UTF8.GetBytes(answer ?? """{"message":"Unknown","code":10004}""")));
    }

    #endregion // Methods

    #region IRestClient

    /// <inheritdoc/>
    public void SetHeader(string key, string value)
    {
    }

    /// <inheritdoc/>
    public void SetCancelToken(CancellationToken cancelToken)
    {
    }

    /// <inheritdoc/>
    public Task<RestResponse> SendAsync(string method,
                                        string endpoint,
                                        CancellationToken cancelToken,
                                        bool headerOnly = false,
                                        string? reason = null,
                                        IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null)
    {
        return AnswerAsync(new DiscordRequest(method, endpoint, null), cancelToken);
    }

    /// <inheritdoc/>
    public Task<RestResponse> SendAsync(string method,
                                        string endpoint,
                                        string json,
                                        CancellationToken cancelToken,
                                        bool headerOnly = false,
                                        string? reason = null,
                                        IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null)
    {
        return AnswerAsync(new DiscordRequest(method, endpoint, json), cancelToken);
    }

    /// <inheritdoc/>
    public Task<RestResponse> SendAsync(string method,
                                        string endpoint,
                                        IReadOnlyDictionary<string, object> multipartParams,
                                        CancellationToken cancelToken,
                                        bool headerOnly = false,
                                        string? reason = null,
                                        IEnumerable<KeyValuePair<string, IEnumerable<string>>>? requestHeaders = null)
    {
        return AnswerAsync(new DiscordRequest(method, endpoint, null), cancelToken);
    }

    #endregion // IRestClient

    #region IDisposable

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    #endregion // IDisposable
}