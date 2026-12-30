namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Metadata of a message
/// </summary>
public sealed class EventSubMetadata
{
    #region Properties

    /// <summary>
    /// ID of the message
    /// </summary>
    public required string MessageId { get; init; }

    /// <summary>
    /// Type of the message
    /// </summary>
    public required string MessageType { get; init; }

    /// <summary>
    /// Time at which Twitch sent the message
    /// </summary>
    public required DateTimeOffset MessageTimestamp { get; init; }

    /// <summary>
    /// Type of the event; only set for notifications and revocations
    /// </summary>
    public string? SubscriptionType { get; init; }

    #endregion // Properties
}