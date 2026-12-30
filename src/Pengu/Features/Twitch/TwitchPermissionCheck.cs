using Pengu.Infrastructure.Bot;

namespace Pengu.Features.Twitch;

/// <summary>
/// Checks the permissions of the bot that an announcement needs
/// </summary>
public static class TwitchPermissionCheck
{
    #region Methods

    /// <summary>
    /// Finds the first permission that the bot lacks in a channel. Without it Discord also denies the following ones, so they
    /// are not listed.
    /// </summary>
    /// <param name="channel">Channel</param>
    /// <param name="mention">Who is mentioned</param>
    /// <param name="role">Mentioned role, or <see langword="null"/> when there is none or it is not known</param>
    /// <returns>Name of the permission, or <see langword="null"/> when none is missing</returns>
    public static string? FindMissing(ServerChannel channel, TwitchMention mention, ServerRole? role)
    {
        if (channel.Permissions.ViewChannel == false)
        {
            return "View Channel";
        }

        if (channel.Permissions.SendMessages == false)
        {
            return "Send Messages";
        }

        var needsMentionEveryone = mention == TwitchMention.Everyone
                                   || (mention == TwitchMention.Role && role is { IsMentionable: false });

        return needsMentionEveryone && channel.Permissions.MentionEveryone == false
                   ? "Mention Everyone"
                   : null;
    }

    #endregion // Methods
}