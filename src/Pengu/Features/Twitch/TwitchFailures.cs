using Pengu.Features.Twitch.Api;
using Pengu.Infrastructure.Database;

namespace Pengu.Features.Twitch;

/// <summary>
/// Classifies the failures of the background services
/// </summary>
public static class TwitchFailures
{
    #region Methods

    /// <summary>
    /// Checks whether the same action can succeed shortly afterwards
    /// </summary>
    /// <param name="exception">Exception</param>
    /// <returns><see langword="true"/> for an unreachable, failing or overloaded Twitch and for transient failures of the database</returns>
    public static bool IsTemporary(Exception exception)
    {
        return exception is TwitchApiException { IsTemporary: true } || DatabaseFailures.FindTransient(exception) != null;
    }

    /// <summary>
    /// Doubles a delay with every failure
    /// </summary>
    /// <param name="minimum">Delay after the first failure</param>
    /// <param name="maximum">Longest delay</param>
    /// <param name="failures">Number of failures in a row, at least one</param>
    /// <returns>Delay</returns>
    public static TimeSpan GetDelay(TimeSpan minimum, TimeSpan maximum, int failures)
    {
        var delay = minimum * Math.Pow(2, Math.Min(failures - 1, 30));

        return delay < maximum ? delay : maximum;
    }

    #endregion // Methods
}