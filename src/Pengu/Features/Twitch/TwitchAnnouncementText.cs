using System.Text;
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

    /// <summary>
    /// Highest number of characters after the placeholders were replaced. Discord allows 4000 for all texts of a message.
    /// </summary>
    public const int MaximumFormattedLength = 2000;

    /// <summary>
    /// Characters that can start formatting, a mention or a link in Discord
    /// </summary>
    private const string SpecialCharacters = "\\*_~`|>#[]()<@:-";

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

    /// <summary>
    /// Replaces the placeholders. The formatting of the text is kept, but the values cannot add any.
    /// </summary>
    /// <param name="text">Text with the placeholders</param>
    /// <param name="streamer">Display name of the channel</param>
    /// <param name="title">Title of the stream; can be empty</param>
    /// <param name="game">Name of the game; can be empty</param>
    /// <param name="url">Address of the channel</param>
    /// <returns>Text for Discord, which ends with an ellipsis when it had to be cut</returns>
    public static string Format(string text, string streamer, string title, string game, string url)
    {
        // A single pass, because a value can look like a placeholder as well.
        var result = _pattern.Replace(text,
                                      match => match.Value switch
                                               {
                                                   StreamerPlaceholder => Escape(streamer),
                                                   TitlePlaceholder => string.IsNullOrWhiteSpace(title) ? "Untitled" : Escape(title),
                                                   GamePlaceholder => string.IsNullOrWhiteSpace(game) ? "an unknown game" : Escape(game),
                                                   UrlPlaceholder => url,
                                                   _ => match.Value
                                               });

        return Cut(result);
    }

    /// <summary>
    /// Makes a value of Twitch plain text in one line
    /// </summary>
    /// <param name="value">Value</param>
    /// <returns>Text that Discord shows like the value</returns>
    public static string Escape(string value)
    {
        var result = new StringBuilder(value.Length);

        foreach (var character in value.ReplaceLineEndings(" "))
        {
            if (SpecialCharacters.Contains(character))
            {
                result.Append('\\');
            }

            result.Append(character);
        }

        return result.ToString();
    }

    /// <summary>
    /// Shortens a text that is too long
    /// </summary>
    /// <param name="text">Text</param>
    /// <returns>Text with at most <see cref="MaximumFormattedLength"/> characters</returns>
    private static string Cut(string text)
    {
        if (text.Length <= MaximumFormattedLength)
        {
            return text;
        }

        var length = MaximumFormattedLength - 1;

        if (char.IsHighSurrogate(text[length - 1]))
        {
            length--;
        }

        // An odd number of backslashes ends with one that would escape the ellipsis.
        if ((length - text.AsSpan(0, length).TrimEnd('\\').Length) % 2 != 0)
        {
            length--;
        }

        return $"{text.AsSpan(0, length)}…";
    }

    #endregion // Methods
}