namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Answer of Twitch to a failed request
/// </summary>
public sealed class TwitchErrorResponse
{
    #region Properties

    /// <summary>
    /// Description of the failure
    /// </summary>
    public string? Message { get; init; }

    #endregion // Properties
}