using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;

namespace Pengu.Features.Twitch;

/// <summary>
/// Reads the login name of a Twitch channel from the input of an administrator
/// </summary>
public static class TwitchChannelName
{
    #region Fields

    /// <summary>
    /// Name with an optional <c>@</c>, or the address of the start page of a channel. A longer path is no match, because its
    /// first segment does not have to be a channel.
    /// </summary>
    private static readonly Regex _pattern = new(@"\A(?:@?(?<login>[A-Za-z0-9_]{1,25})|(?i:(?:https?://)?(?:(?:www|m)\.)?twitch\.tv/)(?<login>[A-Za-z0-9_]{1,25})/?(?:[?#].*)?)\z",
                                                 RegexOptions.CultureInvariant | RegexOptions.Singleline);

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Reads the login name from a name or an address
    /// </summary>
    /// <param name="input">Input</param>
    /// <param name="login">Login name in lower case</param>
    /// <returns><see langword="true"/> when the input is a name or the address of a channel</returns>
    public static bool TryParse(string? input, [NotNullWhen(true)] out string? login)
    {
        var match = _pattern.Match(input?.Trim() ?? string.Empty);

        login = match.Success
                    ? match.Groups["login"].Value.ToLowerInvariant()
                    : null;

        return match.Success;
    }

    #endregion // Methods
}