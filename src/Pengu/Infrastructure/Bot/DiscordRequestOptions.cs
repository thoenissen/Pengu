using Discord;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Creates the options of requests to Discord on which somebody waits
/// </summary>
public static class DiscordRequestOptions
{
    #region Methods

    /// <summary>
    /// Creates options for a request that waits for a rate limit, but is not repeated after a failure
    /// </summary>
    /// <param name="cancellationToken">Ends the request, also while it waits for a rate limit</param>
    /// <returns>Options of the request</returns>
    /// <remarks>
    /// By default, Discord.Net repeats a request that failed with 502 without any delay.
    /// </remarks>
    public static RequestOptions Create(CancellationToken cancellationToken)
    {
        return new RequestOptions
               {
                   CancelToken = cancellationToken,
                   RetryMode = RetryMode.RetryRatelimit
               };
    }

    #endregion // Methods
}