namespace Pengu.Features.Twitch;

/// <summary>
/// Result of the check of the stored credentials
/// </summary>
public enum TwitchCredentialsCheckResult
{
    /// <summary>
    /// Twitch accepts the credentials
    /// </summary>
    Accepted,

    /// <summary>
    /// Twitch does not accept the credentials
    /// </summary>
    Rejected,

    /// <summary>
    /// The credentials could not be checked
    /// </summary>
    NotAvailable
}