using Discord;

namespace Pengu.Features.Twitch;

/// <summary>
/// Creates the message for a stream
/// </summary>
public static class TwitchMessageBuilder
{
    #region Constants

    /// <summary>
    /// First line of a test message
    /// </summary>
    private const string TestMarker = "**Test message** – nobody is mentioned";

    /// <summary>
    /// Color of the frame while the stream is live, which is the purple of Twitch
    /// </summary>
    private const uint LiveColor = 0x9146FF;

    /// <summary>
    /// Color of the frame after the end of the stream
    /// </summary>
    private const uint EndedColor = 0x80848E;

    #endregion // Constants

    #region Methods

    /// <summary>
    /// Creates the content of a message. Parts without a value are left out.
    /// </summary>
    /// <param name="content">Content</param>
    /// <returns>Components</returns>
    public static MessageComponent Build(TwitchMessageContent content)
    {
        var address = $"https://www.twitch.tv/{content.Login}";
        var container = new ContainerBuilder().WithAccentColor(new Color(content.IsEnded ? EndedColor : LiveColor));

        // TODO: Show the profile image smaller than the box art with WithSize(ThumbnailSize.Medium) as soon as a release of Discord.Net contains it.
        AddText(container, CreateChannel(content), content.ProfileImageAddress);

        var details = CreateDetails(content);

        if (details.Length > 0)
        {
            container.AddComponent(new SeparatorBuilder());
            AddText(container, details, content.BoxArtAddress);
        }

        if (content.PreviewAddress != null)
        {
            container.AddComponent(new MediaGalleryBuilder([new MediaGalleryItemProperties(new UnfurledMediaItemProperties(content.PreviewAddress))]));
        }

        container.AddComponent(new ActionRowBuilder().WithButton(ButtonBuilder.CreateLinkButton("Watch on Twitch", address)));
        container.AddComponent(new TextDisplayBuilder($"-# Pengu • Twitch • {TimestampTag.FormatFromDateTimeOffset(content.UpdatedAt, TimestampTagStyles.ShortDateTime)}"));

        return new ComponentBuilderV2([
                                          new TextDisplayBuilder(CreateText(content, address)),
                                          container
                                      ]).Build();
    }

    /// <summary>
    /// Creates the list of those who may be notified. Without it, Discord would notify everybody whom the text mentions.
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">ID of the mentioned role</param>
    /// <returns>Allowed mentions</returns>
    public static AllowedMentions CreateAllowedMentions(TwitchMention mention, ulong? roleId)
    {
        // Every other way to allow nobody omits the types, which Discord does not document.
        var allowedMentions = new AllowedMentions(mention == TwitchMention.Everyone ? AllowedMentionTypes.Everyone : AllowedMentionTypes.None);

        if (mention == TwitchMention.Role && roleId is { } id)
        {
            allowedMentions.RoleIds = [id];
        }

        return allowedMentions;
    }

    /// <summary>
    /// Adds a text to the frame, with an image next to it when there is one
    /// </summary>
    /// <param name="container">Frame</param>
    /// <param name="text">Text</param>
    /// <param name="imageAddress">Address of the image, or <see langword="null"/> when there is none</param>
    private static void AddText(ContainerBuilder container, string text, string? imageAddress)
    {
        var display = new TextDisplayBuilder(text);

        // A section requires an accessory.
        if (string.IsNullOrWhiteSpace(imageAddress) == false)
        {
            container.AddComponent(new SectionBuilder(new ThumbnailBuilder(new UnfurledMediaItemProperties(imageAddress)), [display]));
        }
        else
        {
            container.AddComponent(display);
        }
    }

    /// <summary>
    /// Creates the text above the frame
    /// </summary>
    /// <param name="content">Content</param>
    /// <param name="address">Address of the channel</param>
    /// <returns>Text</returns>
    private static string CreateText(TwitchMessageContent content, string address)
    {
        var text = TwitchAnnouncementText.Format(content.Text, content.DisplayName, content.Title, content.Game, address);

        if (content.IsTest)
        {
            return $"{TestMarker}\n{text}";
        }

        return content.Mention switch
               {
                   TwitchMention.Everyone => $"@everyone {text}",
                   TwitchMention.Role when content.MentionRoleId is { } roleId => $"{MentionUtils.MentionRole(roleId)} {text}",
                   _ => text
               };
    }

    /// <summary>
    /// Creates the text with the name, the state and the address of the channel
    /// </summary>
    /// <param name="content">Content</param>
    /// <returns>Text</returns>
    private static string CreateChannel(TwitchMessageContent content)
    {
        return $"## {TwitchAnnouncementText.Escape(content.DisplayName)}\n{CreateState(content)}\n-# twitch.tv/{TwitchAnnouncementText.Escape(content.Login)}";
    }

    /// <summary>
    /// Creates the line that tells since when the stream is live or that it has ended
    /// </summary>
    /// <param name="content">Content</param>
    /// <returns>Text</returns>
    private static string CreateState(TwitchMessageContent content)
    {
        if (content.IsEnded == false)
        {
            return $"Live since {TimestampTag.FormatFromDateTimeOffset(content.StartedAt, TimestampTagStyles.ShortDateTime)}";
        }

        return content.Duration is { } duration
                   ? $"Stream ended after {FormatDuration(duration)}"
                   : "Stream ended";
    }

    /// <summary>
    /// Formats a duration in hours and minutes, which are rounded down
    /// </summary>
    /// <param name="duration">Duration</param>
    /// <returns>Text</returns>
    private static string FormatDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.FromMinutes(1))
        {
            return "less than a minute";
        }

        var hours = (int)duration.TotalHours;

        return (hours, duration.Minutes) switch
               {
                   (0, var minutes) => $"{minutes} min",
                   (_, 0) => $"{hours} h",
                   (_, var minutes) => $"{hours} h {minutes} min"
               };
    }

    /// <summary>
    /// Creates the text with title and game
    /// </summary>
    /// <param name="content">Content</param>
    /// <returns>Text; empty when there is neither a title nor a game</returns>
    private static string CreateDetails(TwitchMessageContent content)
    {
        var details = new List<string>();

        if (string.IsNullOrWhiteSpace(content.Title) == false)
        {
            details.Add($"### {TwitchAnnouncementText.Escape(content.Title)}");
        }

        if (string.IsNullOrWhiteSpace(content.Game) == false)
        {
            details.Add($"Playing: {TwitchAnnouncementText.Escape(content.Game)}");
        }

        return string.Join('\n', details);
    }

    #endregion // Methods
}