using System.Globalization;

namespace Pengu.Features.Twitch;

/// <summary>
/// Input of the form for a notification
/// </summary>
public sealed class TwitchNotificationInput
{
    #region Constants

    /// <summary>
    /// Value of <see cref="Mention"/> for nobody
    /// </summary>
    public const string MentionNobody = "none";

    /// <summary>
    /// Value of <see cref="Mention"/> for everyone
    /// </summary>
    public const string MentionEveryone = "everyone";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Name or address of the Twitch channel; only used for a new notification
    /// </summary>
    public string? Channel { get; set; }

    /// <summary>
    /// ID of the Discord channel
    /// </summary>
    public string? DiscordChannelId { get; set; }

    /// <summary>
    /// <see cref="MentionNobody"/>, <see cref="MentionEveryone"/> or the ID of a role
    /// </summary>
    public string? Mention { get; set; }

    /// <summary>
    /// Text of the announcement with its placeholders
    /// </summary>
    public string? Text { get; set; }

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates the input that corresponds to a stored notification
    /// </summary>
    /// <param name="notification">Notification</param>
    /// <returns>Input</returns>
    public static TwitchNotificationInput Create(TwitchNotification notification)
    {
        return new TwitchNotificationInput
               {
                   DiscordChannelId = notification.DiscordChannelId.ToString(CultureInfo.InvariantCulture),
                   Mention = notification.Mention switch
                             {
                                 TwitchMention.None => MentionNobody,
                                 TwitchMention.Everyone => MentionEveryone,
                                 _ => notification.MentionRoleId?.ToString(CultureInfo.InvariantCulture)
                             },
                   Text = notification.Text
               };
    }

    #endregion // Methods
}