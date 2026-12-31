namespace Pengu.Features.Twitch;

/// <summary>
/// Everything that the message for a stream shows
/// </summary>
public sealed class TwitchMessageContent
{
    #region Properties

    /// <summary>
    /// Login name of the channel
    /// </summary>
    public required string Login { get; init; }

    /// <summary>
    /// Display name of the channel
    /// </summary>
    public required string DisplayName { get; init; }

    /// <summary>
    /// Address of the profile image of the channel, or <see langword="null"/> when there is none
    /// </summary>
    public string? ProfileImageAddress { get; init; }

    /// <summary>
    /// Text of the announcement with its placeholders
    /// </summary>
    public required string Text { get; init; }

    /// <summary>
    /// Who is mentioned; ignored for a test message
    /// </summary>
    public TwitchMention Mention { get; init; }

    /// <summary>
    /// ID of the mentioned role; only set for <see cref="TwitchMention.Role"/>
    /// </summary>
    public ulong? MentionRoleId { get; init; }

    /// <summary>
    /// Title of the stream; can be empty
    /// </summary>
    public required string Title { get; init; }

    /// <summary>
    /// Name of the game; can be empty
    /// </summary>
    public required string Game { get; init; }

    /// <summary>
    /// Start of the stream
    /// </summary>
    public required DateTimeOffset StartedAt { get; init; }

    /// <summary>
    /// Value indicating whether the stream has ended; the message then shows the end instead of the start
    /// </summary>
    public bool IsEnded { get; init; }

    /// <summary>
    /// Duration of an ended stream, or <see langword="null"/> when its end was missed
    /// </summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>
    /// Time at which the message is sent or changed
    /// </summary>
    public required DateTimeOffset UpdatedAt { get; init; }

    /// <summary>
    /// Address of the box art, or <see langword="null"/> when there is none
    /// </summary>
    public string? BoxArtAddress { get; init; }

    /// <summary>
    /// Address of the preview image, or <see langword="null"/> when there is none
    /// </summary>
    public string? PreviewAddress { get; init; }

    /// <summary>
    /// Value indicating whether the message is marked as a test and mentions nobody
    /// </summary>
    public bool IsTest { get; init; }

    #endregion // Properties
}