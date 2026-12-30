using Discord;

using Pengu.Features.Twitch;
using Pengu.Infrastructure.Bot;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Tests for <see cref="TwitchPermissionCheck"/>
/// </summary>
public class TwitchPermissionCheckTests
{
    #region Methods

    /// <summary>
    /// Only the first missing permission is named, and <i>Mention Everyone</i> only when the mention needs it
    /// </summary>
    /// <param name="permissions">Permissions of the bot</param>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="isMentionable">Value indicating whether everybody can mention the role, or <see langword="null"/> without a role</param>
    /// <param name="expected">Name of the missing permission</param>
    [Theory]
    [InlineData((ChannelPermission)0, TwitchMention.Everyone, null, "View Channel")]
    [InlineData(ChannelPermission.SendMessages | ChannelPermission.MentionEveryone, TwitchMention.None, null, "View Channel")]
    [InlineData(ChannelPermission.ViewChannel, TwitchMention.None, null, "Send Messages")]
    [InlineData(ChannelPermission.ViewChannel, TwitchMention.Everyone, null, "Send Messages")]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages, TwitchMention.None, null, null)]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages, TwitchMention.Everyone, null, "Mention Everyone")]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages, TwitchMention.Role, false, "Mention Everyone")]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages, TwitchMention.Role, true, null)]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages, TwitchMention.Role, null, null)]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages | ChannelPermission.MentionEveryone, TwitchMention.Everyone, null, null)]
    [InlineData(ChannelPermission.ViewChannel | ChannelPermission.SendMessages | ChannelPermission.MentionEveryone, TwitchMention.Role, false, null)]
    public void FirstMissingPermissionIsFound(ChannelPermission permissions, TwitchMention mention, bool? isMentionable, string? expected)
    {
        var channel = new ServerChannel
                      {
                          Id = 1,
                          Name = "channel",
                          Permissions = new ChannelPermissions((ulong)permissions)
                      };
        var role = isMentionable == null
                       ? null
                       : new ServerRole
                         {
                             Id = 2,
                             Name = "role",
                             IsMentionable = isMentionable.Value
                         };

        Assert.Equal(expected, TwitchPermissionCheck.FindMissing(channel, mention, role));
    }

    #endregion // Methods
}