namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Answer to the request of an app access token
/// </summary>
public sealed class TwitchTokenResponse
{
    #region Properties

    /// <summary>
    /// Token
    /// </summary>
    public required string AccessToken { get; init; }

    /// <summary>
    /// Seconds until the token expires
    /// </summary>
    public required int ExpiresIn { get; init; }

    #endregion // Properties
}