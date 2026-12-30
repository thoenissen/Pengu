using System.Text.Json;

using Pengu.Features.Twitch.Api;

namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Message of the EventSub WebSocket
/// </summary>
public sealed class EventSubMessage
{
    #region Constants

    /// <summary>
    /// First message of a connection
    /// </summary>
    public const string Welcome = "session_welcome";

    /// <summary>
    /// Message that contains an event
    /// </summary>
    public const string Notification = "notification";

    /// <summary>
    /// Request to move to another connection
    /// </summary>
    public const string Reconnect = "session_reconnect";

    /// <summary>
    /// Message that a subscription was revoked
    /// </summary>
    public const string Revocation = "revocation";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Metadata
    /// </summary>
    public required EventSubMetadata Metadata { get; init; }

    /// <summary>
    /// Content
    /// </summary>
    public EventSubPayload? Payload { get; init; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Parses a message
    /// </summary>
    /// <param name="text">Text of the message</param>
    /// <returns>Message</returns>
    /// <exception cref="JsonException">The text is no known message</exception>
    public static EventSubMessage Parse(string text)
    {
        return JsonSerializer.Deserialize<EventSubMessage>(text, TwitchApiClient.JsonOptions)
                   ?? throw new JsonException("The message is empty.");
    }

    /// <summary>
    /// Parses the event of a notification
    /// </summary>
    /// <returns>Event</returns>
    /// <exception cref="JsonException">The message contains no event or an unknown one</exception>
    public EventSubEvent ParseEvent()
    {
        return Payload?.Event?.Deserialize<EventSubEvent>(TwitchApiClient.JsonOptions)
                   ?? throw new JsonException("The message contains no event.");
    }

    #endregion // Methods
}