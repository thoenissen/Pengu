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

    #region Methods

    /// <summary>
    /// Compares the client ID and the client secret
    /// </summary>
    /// <param name="other">Other credentials</param>
    /// <returns><see langword="true"/> when both values are the same</returns>
    public bool HasSameValues(TwitchCredentials? other)
    {
        return other != null && ClientId == other.ClientId && ClientSecret == other.ClientSecret;
    }

    #endregion // Methods
}