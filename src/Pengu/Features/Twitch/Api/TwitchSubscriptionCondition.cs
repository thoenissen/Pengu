namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Channel of an EventSub subscription
/// </summary>
public sealed class TwitchSubscriptionCondition
{
    #region Properties

    /// <summary>
    /// User ID of the channel
    /// </summary>
    public string? BroadcasterUserId { get; init; }

    #endregion // Properties
}