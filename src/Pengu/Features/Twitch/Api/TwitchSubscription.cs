namespace Pengu.Features.Twitch.Api;

/// <summary>
/// EventSub subscription
/// </summary>
public sealed class TwitchSubscription
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Status; only an enabled subscription delivers events
    /// </summary>
    public required string Status { get; init; }

    /// <summary>
    /// Type of the events
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Version of the type
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// Channel of the events
    /// </summary>
    public required TwitchSubscriptionCondition Condition { get; init; }

    /// <summary>
    /// Time of the creation
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    #endregion // Properties
}