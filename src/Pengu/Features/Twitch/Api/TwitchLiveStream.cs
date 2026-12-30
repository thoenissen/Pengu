namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Stream that is live
/// </summary>
public sealed class TwitchLiveStream
{
    #region Properties

    /// <summary>
    /// ID of the stream
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// User ID of the channel
    /// </summary>
    public required string UserId { get; init; }

    /// <summary>
    /// Type of the stream
    /// </summary>
    public string? Type { get; init; }

    /// <summary>
    /// Start
    /// </summary>
    public required DateTimeOffset StartedAt { get; init; }

    #endregion // Properties
}