using Discord.WebSocket;

using Microsoft.Extensions.Options;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Asks Discord whether a user is an administrator of the configured server
/// </summary>
/// <remarks>
/// The members are read from the REST API, because the gateway only provides them with a privileged intent.
/// </remarks>
public sealed class ServerAdministratorSource
{
    #region Fields

    /// <summary>
    /// Client signed in with the token of the bot
    /// </summary>
    private readonly DiscordSocketClient _client;

    /// <summary>
    /// Settings of the connection to Discord
    /// </summary>
    private readonly DiscordOptions _options;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<ServerAdministratorSource> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="ServerAdministratorSource"/> class
    /// </summary>
    /// <param name="client">Client signed in with the token of the bot</param>
    /// <param name="options">Settings of the connection to Discord</param>
    /// <param name="logger">Logger</param>
    public ServerAdministratorSource(DiscordSocketClient client, IOptions<DiscordOptions> options, ILogger<ServerAdministratorSource> logger)
    {
        _client = client;
        _options = options.Value;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Determines whether a user has the <i>Administrator</i> permission, which the owner of the server has implicitly.
    /// Throws an exception when Discord cannot be asked.
    /// </summary>
    /// <param name="userId">ID of the user</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when the user is an administrator; <see langword="false"/> also for users who are no member</returns>
    public async Task<bool> IsAdministratorAsync(ulong userId, CancellationToken cancellationToken)
    {
        var requestOptions = DiscordRequestOptions.Create(cancellationToken);
        var server = await _client.Rest.GetGuildAsync(_options.ServerId, requestOptions);

        if (server == null)
        {
            _logger.LogWarning("The bot is not a member of the server {ServerId}, so nobody can sign in.", _options.ServerId);

            return false;
        }

        var member = await server.GetUserAsync(userId, requestOptions);

        return member?.GuildPermissions.Administrator == true;
    }

    #endregion // Methods
}