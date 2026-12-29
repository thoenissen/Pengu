using System.Globalization;

namespace Pengu.Localization;

/// <summary>
/// Languages of the web interface and the bot
/// </summary>
public static class SupportedCultures
{
    #region Constants

    /// <summary>
    /// Name of the default culture
    /// </summary>
    public const string Default = "en";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// Names of all supported cultures
    /// </summary>
    public static IReadOnlyList<string> All { get; } = [Default, "de"];

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Finds the supported culture for a locale reported by Discord
    /// </summary>
    /// <param name="locale">Locale such as <c>de</c> or <c>en-US</c></param>
    /// <returns>The supported culture of the same language, or the default culture</returns>
    public static CultureInfo Resolve(string? locale)
    {
        var language = locale?.Split('-')[0];
        var name = All.FirstOrDefault(culture => string.Equals(culture, language, StringComparison.OrdinalIgnoreCase));

        return CultureInfo.GetCultureInfo(name ?? Default);
    }

    #endregion // Methods
}