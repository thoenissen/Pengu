namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Reason why a shard was not updated
/// </summary>
public sealed class TwitchShardError
{
    #region Properties

    /// <summary>
    /// Description of Twitch
    /// </summary>
    public string? Message { get; init; }

    /// <summary>
    /// Error code
    /// </summary>
    public string? Code { get; init; }

    #endregion // Properties
}