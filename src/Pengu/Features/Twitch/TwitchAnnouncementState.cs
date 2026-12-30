namespace Pengu.Features.Twitch;

/// <summary>
/// State of the announcement of a stream
/// </summary>
public enum TwitchAnnouncementState
{
    /// <summary>
    /// The stream was not announced and never will be: Discord rejected the message, or it is not known whether it exists
    /// </summary>
    None = 0,

    /// <summary>
    /// The stream is announced as long as it is live and its deadline has not passed
    /// </summary>
    Pending = 1,

    /// <summary>
    /// The request to Discord was started, but its outcome is not stored yet
    /// </summary>
    Sending = 2,

    /// <summary>
    /// The message exists and its ID is stored. From now on it is edited when it is not up to date.
    /// </summary>
    Sent = 3,

    /// <summary>
    /// The message was deleted in Discord; it is neither edited nor sent again
    /// </summary>
    Deleted = 4
}