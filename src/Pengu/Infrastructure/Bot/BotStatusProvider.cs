using Discord;
using Discord.WebSocket;

using Microsoft.Extensions.Options;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Provides the state of the bot to the web interface
/// </summary>
public sealed class BotStatusProvider
{
    #region Fields

    /// <summary>
    /// Client connected to Discord
    /// </summary>
    private readonly DiscordSocketClient _client;

    /// <summary>
    /// Settings of the connection to Discord
    /// </summary>
    private readonly DiscordOptions _options;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="BotStatusProvider"/> class
    /// </summary>
    /// <param name="client">Client connected to Discord</param>
    /// <param name="options">Settings of the connection to Discord</param>
    public BotStatusProvider(DiscordSocketClient client, IOptions<DiscordOptions> options)
    {
        _client = client;
        _options = options.Value;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Determines the current state of the bot
    /// </summary>
    /// <returns>State of the bot</returns>
    public BotStatus GetStatus()
    {
        if (string.IsNullOrWhiteSpace(_options.Token))
        {
            return BotStatus.NotConfigured;
        }

        return _client.ConnectionState switch
               {
                   ConnectionState.Connected => BotStatus.Connected,
                   ConnectionState.Connecting => BotStatus.Connecting,
                   _ => BotStatus.Disconnected
               };
    }

    #endregion // Methods
}