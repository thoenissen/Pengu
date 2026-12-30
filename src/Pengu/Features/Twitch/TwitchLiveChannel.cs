namespace Pengu.Features.Twitch;

/// <summary>
/// Observed Twitch channel that is live
/// </summary>
public sealed class TwitchLiveChannel
{
    #region Properties

    /// <summary>
    /// Display name
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Login name
    /// </summary>
    public required string Login { get; init; }

    /// <summary>
    /// Title of the stream
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Name of the game
    /// </summary>
    public required string Game { get; init; }

    #endregion // Properties
}