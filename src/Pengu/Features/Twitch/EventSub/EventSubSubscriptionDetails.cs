namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Subscription of a notification or a revocation
/// </summary>
public sealed class EventSubSubscriptionDetails
{
    #region Properties

    /// <summary>
    /// Status; the reason after a revocation
    /// </summary>
    public string? Status { get; init; }

    #endregion // Properties
}