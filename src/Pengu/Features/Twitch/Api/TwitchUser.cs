namespace Pengu.Features.Twitch.Api;

/// <summary>
/// User of Twitch, to whom a channel belongs
/// </summary>
public sealed class TwitchUser
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Login name
    /// </summary>
    public required string Login { get; init; }

    /// <summary>
    /// Display name
    /// </summary>
    public required string DisplayName { get; init; }

    #endregion // Properties
}