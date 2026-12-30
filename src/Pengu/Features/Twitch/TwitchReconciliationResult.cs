namespace Pengu.Features.Twitch;

/// <summary>
/// Reasons to repeat the reconciliation before its regular interval has passed
/// </summary>
[Flags]
public enum TwitchReconciliationResult
{
    /// <summary>
    /// Nothing has to be repeated
    /// </summary>
    Completed = 0,

    /// <summary>
    /// An answer of Twitch could still have shown an earlier state
    /// </summary>
    FollowUpRequired = 1,

    /// <summary>
    /// A step failed for a reason that can pass shortly
    /// </summary>
    TemporaryFailure = 2
}