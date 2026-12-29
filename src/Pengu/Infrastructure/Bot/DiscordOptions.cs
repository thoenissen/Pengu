namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Settings of the connection to Discord; the application does not start when one is missing
/// </summary>
public sealed class DiscordOptions
{
    #region Constants

    /// <summary>
    /// Configuration key of <see cref="Token"/>
    /// </summary>
    public const string TokenKey = "Discord:Token";

    /// <summary>
    /// Configuration key of <see cref="ServerId"/>
    /// </summary>
    public const string ServerIdKey = "Discord:ServerId";

    /// <summary>
    /// Configuration key of <see cref="ClientSecret"/>
    /// </summary>
    public const string ClientSecretKey = "Discord:ClientSecret";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Token of the bot
    /// </summary>
    public string? Token { get; set; }

    /// <summary>
    /// ID of the only server that the bot serves and whose administrators can sign in
    /// </summary>
    public ulong ServerId { get; set; }

    /// <summary>
    /// OAuth2 client secret for the sign-in
    /// </summary>
    public string? ClientSecret { get; set; }

    #endregion // Properties
}