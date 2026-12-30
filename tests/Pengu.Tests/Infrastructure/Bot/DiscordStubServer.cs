using Discord;

namespace Pengu.Tests.Infrastructure.Bot;

/// <summary>
/// Server that the <see cref="DiscordGatewayStub"/> sends. It contains channels of every kind, and the bot is its only member.
/// </summary>
/// <remarks>
/// Everybody can see the channels and send messages, but not mention everyone. Some channels change this for the bot.
/// </remarks>
public sealed class DiscordStubServer
{
    #region Constants

    /// <summary>
    /// ID of a text channel without a category
    /// </summary>
    public const ulong WelcomeId = 700000000000000041;

    /// <summary>
    /// ID of the announcement channel, in which the bot can mention everyone
    /// </summary>
    public const ulong NewsId = 700000000000000042;

    /// <summary>
    /// ID of a text channel
    /// </summary>
    public const ulong GeneralId = 700000000000000043;

    /// <summary>
    /// ID of a text channel in which the bot cannot send messages
    /// </summary>
    public const ulong RulesId = 700000000000000044;

    /// <summary>
    /// ID of a text channel that the bot cannot see
    /// </summary>
    public const ulong HiddenId = 700000000000000045;

    /// <summary>
    /// ID of a voice channel
    /// </summary>
    public const ulong VoiceId = 700000000000000046;

    /// <summary>
    /// ID of a role that everybody can mention
    /// </summary>
    public const ulong StreamsRoleId = 700000000000000051;

    /// <summary>
    /// ID of a role that not everybody can mention
    /// </summary>
    public const ulong StaffRoleId = 700000000000000052;

    /// <summary>
    /// ID of the managed role of the bot
    /// </summary>
    public const ulong BotRoleId = 700000000000000053;

    /// <summary>
    /// ID of the category that is shown first
    /// </summary>
    private const ulong InformationId = 700000000000000062;

    /// <summary>
    /// ID of the category that is shown last
    /// </summary>
    private const ulong CommunityId = 700000000000000061;

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Name of the channel <see cref="GeneralId"/>
    /// </summary>
    public string GeneralName { get; init; } = "general";

    /// <summary>
    /// Name of the role <see cref="StaffRoleId"/>
    /// </summary>
    public string StaffName { get; init; } = "Staff";

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Creates the JSON of the server. Neither channels nor roles are in the order in which they are shown.
    /// </summary>
    /// <returns>JSON</returns>
    public string CreateContent()
    {
        var channels = string.Join(',',
                                   CreateChannel(HiddenId, ChannelType.Text, "hidden", 3, CommunityId, deny: ChannelPermission.ViewChannel),
                                   CreateChannel(GeneralId, ChannelType.Text, GeneralName, 1, CommunityId),
                                   CreateChannel(VoiceId, ChannelType.Voice, "voice", 0, CommunityId),
                                   CreateChannel(VoiceId + 1, ChannelType.Stage, "stage", 1, CommunityId),
                                   CreateChannel(VoiceId + 2, ChannelType.Forum, "forum", 2, CommunityId),
                                   CreateChannel(CommunityId, ChannelType.Category, "Community", 1),
                                   CreateChannel(NewsId, ChannelType.News, "news", 5, InformationId, ChannelPermission.MentionEveryone),
                                   CreateChannel(RulesId, ChannelType.Text, "rules", 4, InformationId, deny: ChannelPermission.SendMessages),
                                   CreateChannel(InformationId, ChannelType.Category, "Information", 0),
                                   CreateChannel(WelcomeId, ChannelType.Text, "welcome", 9));
        var roles = string.Join(',',
                                CreateRole(DiscordRestClientStub.ServerId, "@everyone", 0, false),
                                CreateRole(StreamsRoleId, "Streams", 1, true),
                                CreateRole(BotRoleId, "Pengu", 3, false),
                                CreateRole(StaffRoleId, StaffName, 2, false));
        var thread = $$"""{"id":"{{VoiceId + 3}}","guild_id":"{{DiscordRestClientStub.ServerId}}","parent_id":"{{GeneralId}}","owner_id":"{{DiscordRestClientStub.OwnerId}}","type":{{(int)ChannelType.PublicThread}},"name":"thread","message_count":0,"member_count":0,"rate_limit_per_user":0,"thread_metadata":{"archived":false,"auto_archive_duration":1440,"archive_timestamp":"2024-01-01T00:00:00+00:00","locked":false} }""";
        var bot = $$"""{"user":{{DiscordRestClientStub.CreateUser(DiscordRestClientStub.ApplicationId)}},"roles":["{{BotRoleId}}"],"joined_at":"2024-01-01T00:00:00+00:00","deaf":false,"mute":false,"flags":0}""";

        return $$"""{"id":"{{DiscordRestClientStub.ServerId}}","name":"server","owner_id":"{{DiscordRestClientStub.OwnerId}}","unavailable":false,"large":false,"member_count":1,"joined_at":"2024-01-01T00:00:00+00:00","afk_timeout":0,"verification_level":0,"default_message_notifications":0,"explicit_content_filter":0,"mfa_level":0,"premium_tier":0,"system_channel_flags":0,"preferred_locale":"en-US","nsfw_level":0,"features":[],"emojis":[],"stickers":[],"presences":[],"voice_states":[],"stage_instances":[],"guild_scheduled_events":[],"roles":[{{roles}}],"channels":[{{channels}}],"threads":[{{thread}}],"members":[{{bot}}]}""";
    }

    /// <summary>
    /// Creates the JSON of a channel
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="type">Type</param>
    /// <param name="name">Name</param>
    /// <param name="position">Position</param>
    /// <param name="categoryId">ID of the category, or <see langword="null"/> for none</param>
    /// <param name="allow">Permission that the bot additionally has in the channel</param>
    /// <param name="deny">Permission that the bot does not have in the channel</param>
    /// <returns>JSON</returns>
    private static string CreateChannel(ulong id, ChannelType type, string name, int position, ulong? categoryId = null, ChannelPermission allow = 0, ChannelPermission deny = 0)
    {
        var category = categoryId == null
                           ? "null"
                           : $"\"{categoryId}\"";

        return $$"""{"id":"{{id}}","type":{{(int)type}},"name":"{{name}}","position":{{position}},"parent_id":{{category}},"bitrate":64000,"user_limit":0,"available_tags":[],"permission_overwrites":[{"id":"{{BotRoleId}}","type":0,"allow":"{{(ulong)allow}}","deny":"{{(ulong)deny}}"}]}""";
    }

    /// <summary>
    /// Creates the JSON of a role
    /// </summary>
    /// <param name="id">ID</param>
    /// <param name="name">Name</param>
    /// <param name="position">Position</param>
    /// <param name="isMentionable">Value indicating whether everybody can mention the role</param>
    /// <returns>JSON</returns>
    private static string CreateRole(ulong id, string name, int position, bool isMentionable)
    {
        var permissions = GuildPermission.ViewChannel | GuildPermission.SendMessages;

        return $$"""{"id":"{{id}}","name":"{{name}}","color":0,"colors":{"primary_color":0},"hoist":false,"mentionable":{{(isMentionable ? "true" : "false")}},"position":{{position}},"permissions":"{{(ulong)permissions}}","managed":{{(id == BotRoleId ? "true" : "false")}},"flags":0}""";
    }

    #endregion // Methods
}