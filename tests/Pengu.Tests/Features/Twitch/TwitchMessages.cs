using System.Text.Json;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Creates messages of the EventSub WebSocket
/// </summary>
public static class TwitchMessages
{
    #region Methods

    /// <summary>
    /// Creates the welcome message
    /// </summary>
    /// <param name="sessionId">ID of the session</param>
    /// <param name="keepaliveTimeoutSeconds">Announced keepalive timeout</param>
    /// <returns>Text of the message</returns>
    public static string CreateWelcome(string sessionId, int keepaliveTimeoutSeconds)
    {
        return Create("session_welcome",
                      null,
                      null,
                      DateTimeOffset.UtcNow,
                      new
                      {
                          session = new
                                    {
                                        id = sessionId,
                                        status = "connected",
                                        keepalive_timeout_seconds = keepaliveTimeoutSeconds,
                                        reconnect_url = (string?)null,
                                        recovery_url = (string?)null
                                    }
                      });
    }

    /// <summary>
    /// Creates a keepalive message
    /// </summary>
    /// <returns>Text of the message</returns>
    public static string CreateKeepalive()
    {
        return Create("session_keepalive",
                      null,
                      null,
                      DateTimeOffset.UtcNow,
                      new
                      {
                      });
    }

    /// <summary>
    /// Creates a reconnect message
    /// </summary>
    /// <param name="sessionId">ID of the session</param>
    /// <param name="address">Address of the new connection</param>
    /// <returns>Text of the message</returns>
    public static string CreateReconnect(string sessionId, Uri address)
    {
        return Create("session_reconnect",
                      null,
                      null,
                      DateTimeOffset.UtcNow,
                      new
                      {
                          session = new
                                    {
                                        id = sessionId,
                                        status = "reconnecting",
                                        keepalive_timeout_seconds = (int?)null,
                                        reconnect_url = address.AbsoluteUri
                                    }
                      });
    }

    /// <summary>
    /// Creates a message that a subscription was revoked
    /// </summary>
    /// <param name="type">Type of the subscription</param>
    /// <returns>Text of the message</returns>
    public static string CreateRevocation(string type)
    {
        return Create("revocation",
                      null,
                      type,
                      DateTimeOffset.UtcNow,
                      new
                      {
                          subscription = new
                                         {
                                             status = "version_removed",
                                             type
                                         }
                      });
    }

    /// <summary>
    /// Creates the notification of an event
    /// </summary>
    /// <param name="type">Type of the event</param>
    /// <param name="timestamp">Time at which Twitch sent the message</param>
    /// <param name="content">Event</param>
    /// <param name="messageId">ID of the message, or <see langword="null"/> for a new one</param>
    /// <returns>Text of the message</returns>
    public static string CreateNotification(string type, DateTimeOffset timestamp, object content, string? messageId = null)
    {
        return Create("notification",
                      messageId,
                      type,
                      timestamp,
                      new
                      {
                          subscription = new
                                         {
                                             status = "enabled",
                                             type
                                         },
                          @event = content
                      });
    }

    /// <summary>
    /// Creates the event of a start
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="streamId">ID of the stream</param>
    /// <param name="startedAt">Start</param>
    /// <param name="type">Type of the stream</param>
    /// <returns>Event</returns>
    public static object CreateStart(string channel, string streamId, DateTimeOffset startedAt, string type = "live")
    {
        return new
               {
                   id = streamId,
                   broadcaster_user_id = channel,
                   broadcaster_user_login = $"login{channel}",
                   type,
                   started_at = startedAt
               };
    }

    /// <summary>
    /// Creates the event of an end
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="streamId">ID of the stream</param>
    /// <returns>Event</returns>
    public static object CreateEnd(string channel, string streamId)
    {
        return new
               {
                   id = streamId,
                   broadcaster_user_id = channel,
                   broadcaster_user_login = $"login{channel}"
               };
    }

    /// <summary>
    /// Creates the event of a change
    /// </summary>
    /// <param name="channel">User ID of the channel</param>
    /// <param name="title">Title</param>
    /// <param name="game">Name of the game</param>
    /// <returns>Event</returns>
    public static object CreateChange(string channel, string title, string game)
    {
        return new
               {
                   broadcaster_user_id = channel,
                   title,
                   language = "en",
                   category_id = "1",
                   category_name = game
               };
    }

    /// <summary>
    /// Creates a message
    /// </summary>
    /// <param name="messageType">Type of the message</param>
    /// <param name="messageId">ID of the message, or <see langword="null"/> for a new one</param>
    /// <param name="subscriptionType">Type of the subscription</param>
    /// <param name="timestamp">Time at which Twitch sent the message</param>
    /// <param name="payload">Content</param>
    /// <returns>Text of the message</returns>
    private static string Create(string messageType, string? messageId, string? subscriptionType, DateTimeOffset timestamp, object payload)
    {
        return JsonSerializer.Serialize(new
                                        {
                                            metadata = new
                                                       {
                                                           message_id = messageId ?? $"{Guid.NewGuid()}",
                                                           message_type = messageType,
                                                           message_timestamp = timestamp,
                                                           subscription_type = subscriptionType
                                                       },
                                            payload
                                        });
    }

    #endregion // Methods
}