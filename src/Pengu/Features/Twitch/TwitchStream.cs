namespace Pengu.Features.Twitch;

/// <summary>
/// Recorded stream of a Twitch channel; a stream that restarts shortly after its end continues its record
/// </summary>
public sealed class TwitchStream
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// ID of the notification of the channel
    /// </summary>
    public int NotificationId { get; set; }

    /// <summary>
    /// ID of the stream at Twitch; the latest one after a restart
    /// </summary>
    public required string TwitchStreamId { get; set; }

    /// <summary>
    /// Title
    /// </summary>
    public required string Title { get; set; }

    /// <summary>
    /// Name of the game
    /// </summary>
    public required string Game { get; set; }

    /// <summary>
    /// First start
    /// </summary>
    public DateTimeOffset StartedAt { get; set; }

    /// <summary>
    /// Start of the current stream at Twitch; later than <see cref="StartedAt"/> after a restart
    /// </summary>
    public DateTimeOffset LiveSince { get; set; }

    /// <summary>
    /// Latest time at which the stream was certainly live
    /// </summary>
    public DateTimeOffset LastSeenLiveAt { get; set; }

    /// <summary>
    /// Value indicating whether the stream is live
    /// </summary>
    public bool IsLive { get; set; }

    /// <summary>
    /// End, or <see langword="null"/> while the stream is live, when the end was missed and when the notification was deleted during
    /// the stream
    /// </summary>
    public DateTimeOffset? EndedAt { get; set; }

    /// <summary>
    /// State of the announcement; a restart that continues the record does not change it
    /// </summary>
    public TwitchAnnouncementState Announcement { get; set; }

    /// <summary>
    /// Time until which the announcement can be sent, or <see langword="null"/> when an event told about the latest start, because
    /// the stream is then announced as long as it is live
    /// </summary>
    /// <remarks>
    /// An event before the deletion of the notification does not count anymore when the channel is added again.
    /// </remarks>
    public DateTimeOffset? AnnouncementDeadline { get; set; }

    /// <summary>
    /// ID of the Discord channel that contains the message
    /// </summary>
    public ulong? DiscordChannelId { get; set; }

    /// <summary>
    /// ID of the message
    /// </summary>
    public ulong? DiscordMessageId { get; set; }

    /// <summary>
    /// Title that the message shows, or <see langword="null"/> when its content is not known
    /// </summary>
    /// <remarks>
    /// The message is out of date when this or one of the following values differs from the record.
    /// </remarks>
    public string? MessageTitle { get; set; }

    /// <summary>
    /// Name of the game that the message shows
    /// </summary>
    public string? MessageGame { get; set; }

    /// <summary>
    /// Address of the box art of <see cref="MessageGame"/>, or <see langword="null"/> when there is none
    /// </summary>
    public string? MessageBoxArtAddress { get; set; }

    /// <summary>
    /// Address of the preview image that the message shows, or <see langword="null"/> when there is none, which includes every
    /// ended stream
    /// </summary>
    public string? MessagePreviewAddress { get; set; }

    /// <summary>
    /// Value indicating whether the message shows the stream as live
    /// </summary>
    public bool IsMessageLive { get; set; }

    /// <summary>
    /// End from which the duration in the message was calculated
    /// </summary>
    public DateTimeOffset? MessageEndedAt { get; set; }

    /// <summary>
    /// Last time at which the message was sent or Discord accepted or rejected a change of it
    /// </summary>
    public DateTimeOffset? MessageUpdatedAt { get; set; }

    #endregion // Properties
}