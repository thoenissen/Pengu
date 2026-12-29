namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Title and game of a channel
/// </summary>
public sealed class TwitchChannel
{
    #region Properties

    /// <summary>
    /// User ID of the channel
    /// </summary>
    public required string BroadcasterId { get; init; }

    /// <summary>
    /// Title of the stream
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Name of the game
    /// </summary>
    public required string GameName { get; init; }

    #endregion // Properties
}