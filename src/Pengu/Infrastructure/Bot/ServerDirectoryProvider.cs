using Discord;
using Discord.WebSocket;

using Microsoft.Extensions.Options;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Provides the channels and roles of the server from the data that the gateway delivers
/// </summary>
public sealed class ServerDirectoryProvider
{
    #region Fields

    /// <summary>
    /// Client connected to Discord
    /// </summary>
    private readonly DiscordSocketClient _client;

    /// <summary>
    /// ID of the server
    /// </summary>
    private readonly ulong _serverId;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerDirectoryProvider"/> class
    /// </summary>
    /// <param name="client">Client connected to Discord</param>
    /// <param name="options">Settings of the connection to Discord</param>
    public ServerDirectoryProvider(DiscordSocketClient client, IOptions<DiscordOptions> options)
    {
        _client = client;
        _serverId = options.Value.ServerId;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Reads the current channels and roles. They stay available while the connection is interrupted.
    /// </summary>
    /// <returns>Channels and roles, or <see langword="null"/> when the bot has not received them yet</returns>
    public ServerDirectory? GetDirectory()
    {
        // Shortly after connecting, the server is known without its channels and without the bot as its member.
        if (_client.GetGuild(_serverId) is not { CurrentUser: { } bot } server)
        {
            return null;
        }

        return new ServerDirectory
               {
                   Channels = [
                                  .. server.Channels.OfType<SocketTextChannel>()
                                                    .Where(IsOffered)
                                                    .OrderBy(channel => channel.Category?.Position ?? -1)
                                                    .ThenBy(channel => channel.Category?.Id)
                                                    .ThenBy(channel => channel.Position)
                                                    .ThenBy(channel => channel.Id)
                                                    .Select(channel => new ServerChannel
                                                                       {
                                                                           Id = channel.Id,
                                                                           Name = channel.Name,
                                                                           CategoryName = channel.Category?.Name,
                                                                           Permissions = bot.GetPermissions(channel)
                                                                       })
                              ],
                   Roles = [
                               .. server.Roles.Where(role => role.IsEveryone == false)
                                              .OrderByDescending(role => role.Position)
                                              .ThenBy(role => role.Id)
                                              .Select(role => new ServerRole
                                                              {
                                                                  Id = role.Id,
                                                                  Name = role.Name,
                                                                  IsMentionable = role.IsMentionable
                                                              })
                           ]
               };
    }

    /// <summary>
    /// Checks whether a channel can be selected
    /// </summary>
    /// <param name="channel">Channel</param>
    /// <returns><see langword="true"/> for text and announcement channels</returns>
    private static bool IsOffered(SocketTextChannel channel)
    {
        // Threads, voice and stage channels have the same base class.
        return channel.GetChannelType() is ChannelType.Text or ChannelType.News;
    }

    #endregion // Methods
}