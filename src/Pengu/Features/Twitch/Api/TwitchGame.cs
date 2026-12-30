namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Game
/// </summary>
public sealed class TwitchGame
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Address of the box art with the placeholders <c>{width}</c> and <c>{height}</c>
    /// </summary>
    public required string BoxArtUrl { get; init; }

    #endregion // Properties
}