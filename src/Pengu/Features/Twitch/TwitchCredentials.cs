namespace Pengu.Features.Twitch;

/// <summary>
/// Credentials of the Twitch application
/// </summary>
/// <remarks>
/// This is not a record, because the text of a record would contain the client secret.
/// </remarks>
public sealed class TwitchCredentials
{
    #region Properties

    /// <summary>
    /// Client ID
    /// </summary>
    public required string ClientId { get; init; }

    /// <summary>
    /// Client secret in plain text
    /// </summary>
    public required string ClientSecret { get; init; }

    #endregion // Properties
}