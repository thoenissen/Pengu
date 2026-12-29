namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Event of one of the used types
/// </summary>
public sealed class EventSubEvent
{
    #region Properties

    /// <summary>
    /// User ID of the channel
    /// </summary>
    public required string BroadcasterUserId { get; init; }

    /// <summary>
    /// ID of the stream; only set for its start and its end
    /// </summary>
    public string? Id { get; init; }

    /// <summary>
    /// Type of the stream; only set for its start
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Start; only set for the start of a stream
    /// </summary>
    public DateTimeOffset? StartedAt { get; init; }

    /// <summary>
    /// New title; only set for a change
    /// </summary>
    public string? Title { get; init; }

    /// <summary>
    /// Name of the new game; only set for a change
    /// </summary>
    public string? CategoryName { get; init; }

    #endregion // Properties
}