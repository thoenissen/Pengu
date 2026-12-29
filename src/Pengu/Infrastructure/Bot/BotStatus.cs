namespace Pengu.Infrastructure.Bot;

/// <summary>
/// State of the connection between the bot and Discord
/// </summary>
public enum BotStatus
{
    /// <summary>
    /// No token is configured, so the bot does not connect
    /// </summary>
    NotConfigured,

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