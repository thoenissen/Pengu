using System.Text.Json;

namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Content of a message
/// </summary>
public sealed class EventSubPayload
{
    #region Properties

    /// <summary>
    /// Session; only set for welcome and reconnect messages
    /// </summary>
    public EventSubSessionDetails? Session { get; init; }

    /// <summary>
    /// Subscription; only set for notifications and revocations
    /// </summary>
    public EventSubSubscriptionDetails? Subscription { get; init; }

    /// <summary>
    /// Event; only set for notifications and read when it is processed, so an unknown format does not prevent storing it
    /// </summary>
    public JsonElement? Event { get; init; }

    #endregion // Properties
}