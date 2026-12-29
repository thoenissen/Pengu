namespace Pengu.Features.Twitch;

/// <summary>
/// State of the connection to Twitch
/// </summary>
public enum TwitchConnectionStatus
{
    /// <summary>
    /// There is no connection; the next attempt follows
    /// </summary>
    Disconnected,

    /// <summary>
    /// The credentials are not complete
    /// </summary>
    NotConfigured,

    /// <summary>
    /// Twitch does not accept the credentials
    /// </summary>
    CredentialsRejected,

    /// <summary>
    /// The connection is being established
    /// </summary>
    Connecting,

    /// <summary>
    /// Events are received
    /// </summary>
    Connected
}