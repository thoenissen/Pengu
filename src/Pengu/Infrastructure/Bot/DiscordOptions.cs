namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Settings of the connection to Discord
/// </summary>
public sealed class DiscordOptions
{
    #region Constants

    /// <summary>
    /// Name of the configuration section
    /// </summary>
    public const string SectionName = "Discord";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Token of the bot; the bot stays offline when it is empty
    /// </summary>
    public string? Token { get; set; }

    #endregion // Properties
}