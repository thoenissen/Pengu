namespace Pengu.Features.Twitch;

/// <summary>
/// Twitch channel whose streams are announced in a Discord channel
/// </summary>
public sealed class TwitchNotification
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public int Id { get; set; }

    /// <summary>
    /// User ID of the Twitch channel; the login name can change
    /// </summary>
    public required string TwitchUserId { get; set; }

    /// <summary>
    /// Login name of the Twitch channel
    /// </summary>
    public required string Login { get; set; }

    /// <summary>
    /// Display name of the Twitch channel
    /// </summary>
    public required string DisplayName { get; set; }

    /// <summary>
    /// Address of the profile image of the Twitch channel, or <see langword="null"/> when it is not known yet
    /// </summary>
    public string? ProfileImageAddress { get; set; }

    /// <summary>
    /// ID of the Discord channel
    /// </summary>
    public ulong DiscordChannelId { get; set; }

    /// <summary>
    /// Who is mentioned
    /// </summary>
    public TwitchMention Mention { get; set; }

    /// <summary>
    /// ID of the mentioned role; only set for <see cref="TwitchMention.Role"/>
    /// </summary>
    public ulong? MentionRoleId { get; set; }

    /// <summary>
    /// Text of the announcement with its placeholders
    /// </summary>
    public required string Text { get; set; }

    /// <summary>
    /// Value indicating whether the channel is not observed at the moment
    /// </summary>
    public bool IsPaused { get; set; }

    /// <summary>
    /// Reason why the last message could not be sent or why Discord rejected a later change of a message, or <see langword="null"/>
    /// when there was no failure
    /// </summary>
    /// <remarks>
    /// Only sending a message and adding the channel again after it was deleted clear it, not a successful change of a message.
    /// </remarks>
    public string? LastError { get; set; }

    /// <summary>
    /// Time of the deletion, or <see langword="null"/> while the notification exists
    /// </summary>
    /// <remarks>
    /// A deleted notification is kept for a while, because its live messages have to be closed and a stream must not be announced
    /// again when the channel is added again. Queries only find it with <c>IgnoreQueryFilters</c>.
    /// </remarks>
    public DateTimeOffset? DeletedAt { get; set; }

    #endregion // Properties
}