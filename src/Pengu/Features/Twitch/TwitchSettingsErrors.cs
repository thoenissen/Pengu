namespace Pengu.Features.Twitch;

/// <summary>
/// Reasons why the Twitch settings were not saved
/// </summary>
[Flags]
public enum TwitchSettingsErrors
{
    /// <summary>
    /// The settings were saved
    /// </summary>
    None = 0,

    /// <summary>
    /// The client ID is missing
    /// </summary>
    MissingClientId = 1,

    /// <summary>
    /// The client secret is missing and none is stored
    /// </summary>
    MissingClientSecret = 2
}