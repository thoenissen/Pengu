namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Answer to the update of shards
/// </summary>
/// <remarks>
/// The status of the answer is also successful when no shard was updated.
/// </remarks>
public sealed class TwitchShardUpdate
{
    #region Properties

    /// <summary>
    /// Shards that were not updated
    /// </summary>
    public IReadOnlyList<TwitchShardError>? Errors { get; init; }

    #endregion // Properties
}