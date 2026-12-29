namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Session that is assigned to a shard
/// </summary>
public sealed class TwitchShardTransport
{
    #region Properties

    /// <summary>
    /// ID of the WebSocket session
    /// </summary>
    public string? SessionId { get; init; }

    #endregion // Properties
}