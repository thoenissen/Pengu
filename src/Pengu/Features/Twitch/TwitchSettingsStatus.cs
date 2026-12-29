namespace Pengu.Features.Twitch;

/// <summary>
/// Twitch settings as they may be shown, without the client secret
/// </summary>
public sealed class TwitchSettingsStatus
{
    #region Properties

    /// <summary>
    /// Client ID, or <see langword="null"/> when none is stored
    /// </summary>
    public required string? ClientId { get; init; }

    /// <summary>
    /// Value indicating whether a client secret is stored
    /// </summary>
    public required bool IsClientSecretSet { get; init; }

    #endregion // Properties
}