namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Shard of a conduit
/// </summary>
public sealed class TwitchShard
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Status; only an enabled shard receives events
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Session that is assigned to the shard
    /// </summary>
    public TwitchShardTransport? Transport { get; init; }

    #endregion // Properties
}