using System.Net;

using Discord;
using Discord.Net;
using Discord.WebSocket;

using Microsoft.Extensions.Options;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Sends messages to the channels of the server, edits them and tells whether a failed request can have had an effect nevertheless
/// </summary>
/// <remarks>
/// A request is never repeated here. Only the caller knows whether a message may be sent again.
/// </remarks>
public sealed class ServerMessageSender
{
    #region Constants

    /// <summary>
    /// Error for an outcome that is not known
    /// </summary>
    public const string UnknownOutcomeError = "Discord did not confirm the message. It may be missing.";

    /// <summary>
    /// Error for a change whose outcome is not known
    /// </summary>
    private const string UnknownEditOutcomeError = "Discord did not confirm the change of the message.";

    /// <summary>
    /// Error for a bot without a connection
    /// </summary>
    private const string NotConnectedError = "The bot is not connected to Discord.";

    /// <summary>
    /// Error for a Discord that does not accept requests at the moment
    /// </summary>
    private const string NotReachableError = "Discord is not reachable.";

    /// <summary>
    /// Error for a missing channel
    /// </summary>
    private const string MissingChannelError = "The Discord channel does not exist anymore.";

    /// <summary>
    /// Error for a missing message
    /// </summary>
    private const string MissingMessageError = "The message does not exist anymore.";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Client connected to Discord
    /// </summary>
    private readonly DiscordSocketClient _client;

    /// <summary>
    /// ID of the server
    /// </summary>
    private readonly ulong _serverId;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<ServerMessageSender> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerMessageSender"/> class
    /// </summary>
    /// <param name="client">Client connected to Discord</param>
    /// <param name="options">Settings of the connection to Discord</param>
    /// <param name="logger">Logger</param>
    public ServerMessageSender(DiscordSocketClient client, IOptions<DiscordOptions> options, ILogger<ServerMessageSender> logger)
    {
        _client = client;
        _serverId = options.Value.ServerId;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Checks without a request whether a message can be sent to a channel at the moment
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <returns>Failure, or <see langword="null"/> when nothing is known that prevents the message</returns>
    public ServerMessageResult? CheckChannel(ulong channelId)
    {
        return FindChannel(channelId, ServerMessageStatus.Rejected, out _);
    }

    /// <summary>
    /// Sends a message to a channel of the server
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <param name="components">Content</param>
    /// <param name="allowedMentions">Who may be notified</param>
    /// <param name="timeout">Longest duration of the request; there is no other way to cancel it, because the outcome would not be known</param>
    /// <returns>Result</returns>
    public async Task<ServerMessageResult> SendAsync(ulong channelId, MessageComponent components, AllowedMentions allowedMentions, TimeSpan timeout)
    {
        if (FindChannel(channelId, ServerMessageStatus.Rejected, out var channel) is { } failure)
        {
            return failure;
        }

        using (var timeoutSource = new CancellationTokenSource(timeout))
        {
            try
            {
                var message = await channel!.SendMessageAsync(components: components,
                                                              allowedMentions: allowedMentions,
                                                              options: DiscordRequestOptions.CreateWithoutWaiting(timeoutSource.Token));

                return new ServerMessageResult
                       {
                           Status = ServerMessageStatus.Sent,
                           ChannelId = channelId,
                           MessageId = message.Id
                       };
            }
            catch (Exception exception)
            {
                var result = Classify(exception);

                if (result.Status == ServerMessageStatus.Unknown)
                {
                    _logger.LogWarning(exception, "It is not known whether Discord created a message in the channel {ChannelId}.", channelId);
                }

                return result;
            }
        }
    }

    /// <summary>
    /// Replaces the content of a message of the bot in a channel of the server. This can be repeated without harm.
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <param name="messageId">ID of the message</param>
    /// <param name="components">New content</param>
    /// <param name="allowedMentions">Whom the message may mention; Discord notifies nobody of a change</param>
    /// <param name="timeout">Longest duration of the request; there is no other way to cancel it, because the outcome would not be known</param>
    /// <returns>Result</returns>
    public async Task<ServerMessageResult> EditAsync(ulong channelId, ulong messageId, MessageComponent components, AllowedMentions allowedMentions, TimeSpan timeout)
    {
        // A deleted channel took its messages with it.
        if (FindChannel(channelId, ServerMessageStatus.Missing, out var channel) is { } failure)
        {
            return failure;
        }

        using (var timeoutSource = new CancellationTokenSource(timeout))
        {
            try
            {
                await channel!.ModifyMessageAsync(messageId,
                                                  properties =>
                                                  {
                                                      properties.Components = components;
                                                      properties.AllowedMentions = allowedMentions;

                                                      // Discord.Net only sets the flag on its own for a new message.
                                                      properties.Flags = MessageFlags.ComponentsV2;
                                                  },
                                                  DiscordRequestOptions.CreateWithoutWaiting(timeoutSource.Token));

                return new ServerMessageResult
                       {
                           Status = ServerMessageStatus.Sent,
                           ChannelId = channelId,
                           MessageId = messageId
                       };
            }
            catch (HttpException exception) when (exception.DiscordCode is DiscordErrorCode.UnknownMessage or DiscordErrorCode.UnknownChannel)
            {
                return CreateFailure(ServerMessageStatus.Missing, exception.DiscordCode == DiscordErrorCode.UnknownMessage ? MissingMessageError : MissingChannelError);
            }
            catch (Exception exception)
            {
                var result = Classify(exception);

                if (result.Status != ServerMessageStatus.Unknown)
                {
                    return result;
                }

                _logger.LogWarning(exception, "It is not known whether Discord changed the message {MessageId} in the channel {ChannelId}.", messageId, channelId);

                return CreateFailure(ServerMessageStatus.Unknown, UnknownEditOutcomeError);
            }
        }
    }

    /// <summary>
    /// Creates the result for a failure
    /// </summary>
    /// <param name="status">Outcome</param>
    /// <param name="error">Description of the failure</param>
    /// <returns>Result</returns>
    private static ServerMessageResult CreateFailure(ServerMessageStatus status, string error)
    {
        return new ServerMessageResult
               {
                   Status = status,
                   Error = error
               };
    }

    /// <summary>
    /// Determines the outcome of a failed request
    /// </summary>
    /// <param name="exception">Exception</param>
    /// <returns>Result; the outcome is unknown unless the exception proves that the request had no effect</returns>
    private static ServerMessageResult Classify(Exception exception)
    {
        return exception switch
               {
                   RateLimitedException => CreateFailure(ServerMessageStatus.NotAvailable, NotReachableError),
                   HttpRequestException
                   {
                       HttpRequestError: HttpRequestError.NameResolutionError
                                         or HttpRequestError.ConnectionError
                                         or HttpRequestError.SecureConnectionError
                                         or HttpRequestError.ProxyTunnelError
                   } => CreateFailure(ServerMessageStatus.NotAvailable, NotReachableError),
                   HttpException { HttpCode: >= HttpStatusCode.BadRequest and < HttpStatusCode.InternalServerError } rejection => CreateFailure(ServerMessageStatus.Rejected, Describe(rejection)),
                   _ => CreateFailure(ServerMessageStatus.Unknown, UnknownOutcomeError)
               };
    }

    /// <summary>
    /// Describes why Discord rejected a message
    /// </summary>
    /// <param name="exception">Exception</param>
    /// <returns>Description</returns>
    private static string Describe(HttpException exception)
    {
        return exception.DiscordCode switch
               {
                   // Discord.Net gives these two codes names that do not match their meaning at Discord.
                   DiscordErrorCode.MissingPermissions => "The bot lacks the permission View Channel in the Discord channel.",
                   DiscordErrorCode.InsufficientPermissions => "The bot lacks the permission Send Messages in the Discord channel.",
                   DiscordErrorCode.UnknownChannel => MissingChannelError,
                   _ => $"Discord rejected the message: {exception.Reason ?? $"status {(int)exception.HttpCode}"}"
               };
    }

    /// <summary>
    /// Finds a channel of the server in the data of the gateway, so that no message can reach another server
    /// </summary>
    /// <param name="channelId">ID of the channel</param>
    /// <param name="missingStatus">Outcome when the channel does not exist</param>
    /// <param name="channel">Channel, or <see langword="null"/> when there is a failure</param>
    /// <returns>Failure, or <see langword="null"/> when the channel was found</returns>
    private ServerMessageResult? FindChannel(ulong channelId, ServerMessageStatus missingStatus, out SocketTextChannel? channel)
    {
        channel = null;

        // The server stays known without a connection. A request would then usually fail with an unknown outcome.
        if (_client.ConnectionState != ConnectionState.Connected)
        {
            return CreateFailure(ServerMessageStatus.NotAvailable, NotConnectedError);
        }

        // Before the client is connected, it knows every server of the bot, also the ones that are not available.
        if (_client.GetGuild(_serverId) is not { } server)
        {
            return CreateFailure(ServerMessageStatus.Rejected, "The bot is not a member of the server.");
        }

        // The content of the server follows shortly after connecting.
        if (server.CurrentUser == null)
        {
            return CreateFailure(ServerMessageStatus.NotAvailable, NotConnectedError);
        }

        if (server.IsConnected == false)
        {
            return CreateFailure(ServerMessageStatus.NotAvailable, NotReachableError);
        }

        channel = server.GetTextChannel(channelId);

        return channel == null
                   ? CreateFailure(missingStatus, MissingChannelError)
                   : null;
    }

    #endregion // Methods
}