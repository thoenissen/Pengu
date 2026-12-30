namespace Pengu.Features.Twitch;

/// <summary>
/// Reasons why a notification was not saved
/// </summary>
[Flags]
public enum TwitchNotificationErrors
{
    /// <summary>
    /// The notification was saved
    /// </summary>
    None = 0,

    /// <summary>
    /// The Twitch channel is missing
    /// </summary>
    MissingChannel = 1,

    /// <summary>
    /// The input is neither the name nor the address of a Twitch channel
    /// </summary>
    InvalidChannel = 2,

    /// <summary>
    /// Twitch does not know the channel
    /// </summary>
    UnknownChannel = 4,

    /// <summary>
    /// There is a notification for the channel already
    /// </summary>
    AlreadyConfigured = 8,

    /// <summary>
    /// The credentials to look the channel up are missing
    /// </summary>
    MissingCredentials = 16,

    /// <summary>
    /// Twitch does not accept the credentials
    /// </summary>
    RejectedCredentials = 32,

    /// <summary>
    /// Twitch did not answer
    /// </summary>
    TwitchNotAvailable = 64,

    /// <summary>
    /// The channels and roles of the server are not known, so the selection cannot be checked
    /// </summary>
    ServerNotAvailable = 128,

    /// <summary>
    /// The Discord channel is missing or not offered
    /// </summary>
    InvalidDiscordChannel = 256,

    /// <summary>
    /// The mention is missing or not offered
    /// </summary>
    InvalidMention = 512,

    /// <summary>
    /// The text is missing
    /// </summary>
    MissingText = 1024,

    /// <summary>
    /// The text is longer than <see cref="TwitchAnnouncementText.MaximumLength"/>
    /// </summary>
    TextTooLong = 2048,

    /// <summary>
    /// The text contains a placeholder that does not exist
    /// </summary>
    UnknownPlaceholder = 4096
}