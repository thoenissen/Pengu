namespace Pengu.Infrastructure.Bot;

/// <summary>
/// State of the connection between the bot and Discord
/// </summary>
public enum BotStatus
{
    /// <summary>
    /// The bot is not connected
    /// </summary>
    Disconnected,

    /// <summary>
    /// The bot is establishing the connection
    /// </summary>
    Connecting,

    /// <summary>
    /// The bot is connected
    /// </summary>
    Connected
}