namespace Pengu.Components.Pages;

/// <summary>
/// Input of the form on the settings page
/// </summary>
public sealed class SettingsInput
{
    #region Properties

    /// <summary>
    /// Client ID of the Twitch application
    /// </summary>
    public string? ClientId { get; set; }

    /// <summary>
    /// New client secret of the Twitch application; empty to keep the stored one
    /// </summary>
    public string? ClientSecret { get; set; }

    #endregion // Properties
}