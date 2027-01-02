using Discord;

using Pengu.Features.Twitch;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchMessageBuilder"/>
/// </summary>
public class TwitchMessageBuilderTests
{
    #region Constants

    /// <summary>
    /// ID of the mentioned role
    /// </summary>
    private const ulong RoleId = 700000000000000051;

    /// <summary>
    /// Address of the profile image
    /// </summary>
    private const string ProfileImageAddress = "https://example.com/profile.png";

    /// <summary>
    /// Last line of the frame
    /// </summary>
    private const string Footer = "-# Pengu • Twitch • <t:1700000600:f>";

    /// <summary>
    /// Address of the box art
    /// </summary>
    private const string BoxArtAddress = "https://example.com/box-art.jpg";

    /// <summary>
    /// Address of the preview image
    /// </summary>
    private const string PreviewAddress = "https://example.com/preview.jpg";

    #endregion // Constants

    #region Methods

    /// <summary>
    /// The message has the layout of the concept
    /// </summary>
    [Fact]
    public void MessageIsComplete()
    {
        var message = TwitchMessageBuilder.Build(CreateContent(mention: TwitchMention.Everyone));

        Assert.Equal(2, message.Components.Count);
        Assert.Equal("@everyone Name is live", Assert.IsType<TextDisplayComponent>(message.Components.First()).Content);

        var components = GetContainer(message).Components.ToList();

        Assert.Equal([ComponentType.Section, ComponentType.Separator, ComponentType.Section, ComponentType.MediaGallery, ComponentType.ActionRow, ComponentType.TextDisplay], components.Select(component => component.Type));

        var author = (SectionComponent)components[0];

        Assert.Equal("## Name\nLive since <t:1700000000:f>\n-# twitch.tv/some\\_name", Assert.IsType<TextDisplayComponent>(Assert.Single(author.Components)).Content);
        Assert.Equal(ProfileImageAddress, Assert.IsType<ThumbnailComponent>(author.Accessory).Media.Url);

        var section = (SectionComponent)components[2];

        Assert.Equal("### A \\*title\\*\nPlaying: Chess", Assert.IsType<TextDisplayComponent>(Assert.Single(section.Components)).Content);
        Assert.Equal(BoxArtAddress, Assert.IsType<ThumbnailComponent>(section.Accessory).Media.Url);
        Assert.Equal(PreviewAddress, Assert.Single(((MediaGalleryComponent)components[3]).Items).Media.Url);

        var button = Assert.IsType<ButtonComponent>(Assert.Single(((ActionRowComponent)components[4]).Components));

        Assert.Equal((ButtonStyle.Link, "Watch on Twitch", "https://www.twitch.tv/some_name"), (button.Style, button.Label, button.Url));
        Assert.Equal(Footer, ((TextDisplayComponent)components[5]).Content);
    }

    /// <summary>
    /// The frame is purple while the stream is live and grey after its end
    /// </summary>
    /// <param name="isEnded">Value indicating whether the stream has ended</param>
    /// <param name="color">Expected color</param>
    [Theory]
    [InlineData(false, 0x9146FFu)]
    [InlineData(true, 0x80848Eu)]
    public void ColorShowsWhetherStreamIsLive(bool isEnded, uint color)
    {
        var container = GetContainer(TwitchMessageBuilder.Build(CreateContent(isEnded: isEnded)));

        Assert.Equal(color, container.AccentColor);
    }

    /// <summary>
    /// Without a profile image, the name is shown alone, and its characters do not format it
    /// </summary>
    /// <param name="profileImageAddress">Address of the profile image</param>
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void MissingProfileImageIsLeftOut(string? profileImageAddress)
    {
        var components = GetContainer(TwitchMessageBuilder.Build(CreateContent(displayName: "some_name", profileImageAddress: profileImageAddress))).Components;

        Assert.StartsWith("## some\\_name\n", Assert.IsType<TextDisplayComponent>(components.First()).Content);
        Assert.Single(components.OfType<SectionComponent>());
    }

    /// <summary>
    /// Without title, game, box art or preview image, the rest of the message is still valid
    /// </summary>
    /// <param name="hasTitle">Value indicating whether there is a title</param>
    /// <param name="hasGame">Value indicating whether there is a game</param>
    /// <param name="hasBoxArt">Value indicating whether there is a box art</param>
    /// <param name="hasPreview">Value indicating whether there is a preview image</param>
    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, true, true, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, false)]
    [InlineData(true, false, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, true, true)]
    public void MissingPartsAreLeftOut(bool hasTitle, bool hasGame, bool hasBoxArt, bool hasPreview)
    {
        var components = GetContainer(TwitchMessageBuilder.Build(CreateContent(hasTitle ? "Title" : string.Empty,
                                                                               hasGame ? "Game" : string.Empty,
                                                                               hasBoxArt ? BoxArtAddress : null,
                                                                               hasPreview ? PreviewAddress : null))).Components;
        List<string> details = [.. hasTitle ? ["### Title"] : Array.Empty<string>(), .. hasGame ? ["Playing: Game"] : Array.Empty<string>()];
        var sections = components.OfType<SectionComponent>()
                                 .ToList();
        var texts = sections.SelectMany(section => section.Components)
                            .Concat(components)
                            .OfType<TextDisplayComponent>()
                            .Select(component => component.Content);

        Assert.Equal(hasBoxArt && details.Count > 0, sections.Count == 2);
        Assert.Equal(["## Name\nLive since <t:1700000000:f>\n-# twitch.tv/some\\_name", .. details.Count > 0 ? [string.Join('\n', details)] : Array.Empty<string>(), Footer], texts);
        Assert.Equal(details.Count > 0 ? 1 : 0, components.OfType<SeparatorComponent>().Count());
        Assert.Equal(hasPreview ? 1 : 0, components.OfType<MediaGalleryComponent>().Count());
        Assert.Single(components.OfType<ActionRowComponent>());
    }

    /// <summary>
    /// Only the configured mention is added to the text and may notify somebody
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Expected text</param>
    /// <param name="types">Expected types that may be notified</param>
    [Theory]
    [InlineData(TwitchMention.None, null, "Name is live", AllowedMentionTypes.None)]
    [InlineData(TwitchMention.Role, RoleId, "<@&700000000000000051> Name is live", AllowedMentionTypes.None)]
    [InlineData(TwitchMention.Everyone, null, "@everyone Name is live", AllowedMentionTypes.Everyone)]
    public void OnlyConfiguredMentionIsAllowed(TwitchMention mention, ulong? roleId, string text, AllowedMentionTypes types)
    {
        var message = TwitchMessageBuilder.Build(CreateContent(mention: mention, roleId: roleId));
        var allowedMentions = TwitchMessageBuilder.CreateAllowedMentions(mention, roleId);

        Assert.Equal(text, ((TextDisplayComponent)message.Components.First()).Content);
        Assert.Equal(types, allowedMentions.AllowedTypes);
        Assert.Equal(roleId == null ? [] : [roleId.Value], allowedMentions.RoleIds ?? []);
        Assert.Empty(allowedMentions.UserIds ?? []);
    }

    /// <summary>
    /// A test message starts with a marker instead of the configured mention
    /// </summary>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    [Theory]
    [InlineData(TwitchMention.Role, RoleId)]
    [InlineData(TwitchMention.Everyone, null)]
    public void TestMessageIsMarkedAndMentionsNobody(TwitchMention mention, ulong? roleId)
    {
        var message = TwitchMessageBuilder.Build(CreateContent(mention: mention, roleId: roleId, isTest: true));

        Assert.Equal("**Test message** – nobody is mentioned\nName is live", ((TextDisplayComponent)message.Components.First()).Content);
    }

    /// <summary>
    /// After the end, the message shows the end instead of the start, with the duration when it is known
    /// </summary>
    /// <param name="seconds">Duration in seconds, or <see langword="null"/> when the end was missed</param>
    /// <param name="text">Expected text</param>
    [Theory]
    [InlineData(null, "Stream ended")]
    [InlineData(-1, "Stream ended after less than a minute")]
    [InlineData(59, "Stream ended after less than a minute")]
    [InlineData(60, "Stream ended after 1 min")]
    [InlineData((59 * 60) + 59, "Stream ended after 59 min")]
    [InlineData(60 * 60, "Stream ended after 1 h")]
    [InlineData(((3 * 60) + 25) * 60, "Stream ended after 3 h 25 min")]
    [InlineData(((26 * 60) + 5) * 60, "Stream ended after 26 h 5 min")]
    public void EndReplacesStart(int? seconds, string text)
    {
        var components = GetContainer(TwitchMessageBuilder.Build(CreateContent(profileImageAddress: null,
                                                                               boxArtAddress: null,
                                                                               previewAddress: null,
                                                                               isEnded: true,
                                                                               duration: seconds is { } value ? TimeSpan.FromSeconds(value) : null))).Components;

        Assert.Equal([$"## Name\n{text}\n-# twitch.tv/some\\_name", "### A \\*title\\*\nPlaying: Chess", Footer], components.OfType<TextDisplayComponent>().Select(component => component.Content));
        Assert.Single(components.OfType<ActionRowComponent>());
    }

    /// <summary>
    /// The longest values that Twitch and the settings allow do not exceed the limit of Discord for all texts together
    /// </summary>
    [Fact]
    public void LongestValuesAreAccepted()
    {
        var text = string.Concat(Enumerable.Repeat(TwitchAnnouncementText.TitlePlaceholder, TwitchAnnouncementText.MaximumLength / TwitchAnnouncementText.TitlePlaceholder.Length));
        var message = TwitchMessageBuilder.Build(CreateContent(new string('*', 140), new string('*', 255), mention: TwitchMention.Role, roleId: RoleId, text: text, displayName: new string('_', 25)));
        var components = GetContainer(message).Components;
        var texts = components.OfType<SectionComponent>()
                              .SelectMany(section => section.Components)
                              .Concat(components)
                              .Concat(message.Components)
                              .OfType<TextDisplayComponent>()
                              .Select(component => component.Content)
                              .ToList();

        Assert.Equal(4, texts.Count);
        Assert.InRange(texts.Sum(content => content.Length), TwitchAnnouncementText.MaximumFormattedLength, 4000);
    }

    /// <summary>
    /// Finds the frame of a message
    /// </summary>
    /// <param name="message">Message</param>
    /// <returns>Frame</returns>
    private static ContainerComponent GetContainer(MessageComponent message)
    {
        return Assert.IsType<ContainerComponent>(message.Components.Last());
    }

    /// <summary>
    /// Creates the content of a message
    /// </summary>
    /// <param name="title">Title</param>
    /// <param name="game">Name of the game</param>
    /// <param name="boxArtAddress">Address of the box art</param>
    /// <param name="previewAddress">Address of the preview image</param>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="roleId">Mentioned role</param>
    /// <param name="text">Text</param>
    /// <param name="isTest">Value indicating whether it is a test message</param>
    /// <param name="isEnded">Value indicating whether the stream has ended</param>
    /// <param name="duration">Duration</param>
    /// <param name="displayName">Display name of the channel</param>
    /// <param name="profileImageAddress">Address of the profile image</param>
    /// <returns>Content</returns>
    private static TwitchMessageContent CreateContent(string title = "A *title*",
                                                      string game = "Chess",
                                                      string? boxArtAddress = BoxArtAddress,
                                                      string? previewAddress = PreviewAddress,
                                                      TwitchMention mention = TwitchMention.None,
                                                      ulong? roleId = null,
                                                      string text = "{streamer} is live",
                                                      bool isTest = false,
                                                      bool isEnded = false,
                                                      TimeSpan? duration = null,
                                                      string displayName = "Name",
                                                      string? profileImageAddress = ProfileImageAddress)
    {
        return new TwitchMessageContent
               {
                   Login = "some_name",
                   DisplayName = displayName,
                   ProfileImageAddress = profileImageAddress,
                   Text = text,
                   Mention = mention,
                   MentionRoleId = roleId,
                   Title = title,
                   Game = game,
                   StartedAt = DateTimeOffset.FromUnixTimeSeconds(1700000000),
                   UpdatedAt = DateTimeOffset.FromUnixTimeSeconds(1700000600),
                   BoxArtAddress = boxArtAddress,
                   PreviewAddress = previewAddress,
                   IsTest = isTest,
                   IsEnded = isEnded,
                   Duration = duration
               };
    }

    #endregion // Methods
}