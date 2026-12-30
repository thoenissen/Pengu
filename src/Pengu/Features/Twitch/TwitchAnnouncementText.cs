using System.Text.RegularExpressions;

namespace Pengu.Features.Twitch;

/// <summary>
/// Rules for the text of an announcement
/// </summary>
public static class TwitchAnnouncementText
{
    #region Constants

    /// <summary>
    /// Placeholder for the display name of the channel
    /// </summary>
    public const string StreamerPlaceholder = "{streamer}";

    /// <summary>
    /// Placeholder for the title of the stream
    /// </summary>
    public const string TitlePlaceholder = "{title}";

    /// <summary>
    /// Placeholder for the name of the game
    /// </summary>
    public const string GamePlaceholder = "{game}";

    /// <summary>
    /// Placeholder for the address of the channel
    /// </summary>
    public const string UrlPlaceholder = "{url}";

    /// <summary>
    /// Text of a new notification
    /// </summary>
    public const string Default = $"{StreamerPlaceholder} is now live on Twitch!";

    /// <summary>
    /// Highest number of characters
    /// </summary>
    public const int MaximumLength = 500;

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Everything that looks like a placeholder; a single brace does not
    /// </summary>
    private static readonly Regex _pattern = new(@"\{[^{}]*\}", RegexOptions.CultureInvariant);

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Finds the placeholders that do not exist. The case and spaces matter.
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>Unknown placeholders with their braces, each one once</returns>
    public static IReadOnlyList<string> FindUnknownPlaceholders(string text)
    {
        return [
                   .. _pattern.Matches(text)
                              .Select(match => match.Value)
                              .Where(placeholder => placeholder is not (StreamerPlaceholder or TitlePlaceholder or GamePlaceholder or UrlPlaceholder))
                              .Distinct()
               ];
    }

    #endregion // Methods
}