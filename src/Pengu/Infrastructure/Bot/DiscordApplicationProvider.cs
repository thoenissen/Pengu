using System.Globalization;

using Discord.WebSocket;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Provides the Discord application that the bot belongs to
/// </summary>
public sealed class DiscordApplicationProvider
{
    #region Fields

    /// <summary>
    /// Client signed in with the token of the bot
    /// </summary>
    private readonly DiscordSocketClient _client;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="DiscordApplicationProvider"/> class
    /// </summary>
    /// <param name="client">Client signed in with the token of the bot</param>
    public DiscordApplicationProvider(DiscordSocketClient client)
    {
        _client = client;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Reads the OAuth2 client ID; only the first successful call sends a request, because the client keeps the result
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Client ID</returns>
    public async Task<string> GetClientIdAsync(CancellationToken cancellationToken)
    {
        var application = await _client.GetApplicationInfoAsync(DiscordRequestOptions.Create(cancellationToken));

        return application.Id.ToString(CultureInfo.InvariantCulture);
    }

    #endregion // Methods
}