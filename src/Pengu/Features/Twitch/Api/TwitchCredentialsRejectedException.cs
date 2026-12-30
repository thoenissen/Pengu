namespace Pengu.Features.Twitch.Api;

/// <summary>
/// Twitch does not accept the credentials of the application
/// </summary>
public sealed class TwitchCredentialsRejectedException : Exception
{
    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="TwitchCredentialsRejectedException"/> class
    /// </summary>
    public TwitchCredentialsRejectedException()
        : base("Twitch rejected the credentials.")
    {
    }

    #endregion // Constructor
}