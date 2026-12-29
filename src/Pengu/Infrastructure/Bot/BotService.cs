using System.Globalization;

using Discord;
using Discord.Interactions;
using Discord.WebSocket;

using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Options;

using Pengu.Localization;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Runs the Discord bot for the lifetime of the application
/// </summary>
public sealed class BotService : BackgroundService
{
    #region Fields

    /// <summary>
    /// Client connected to Discord
    /// </summary>
    private readonly DiscordSocketClient _client;

    /// <summary>
    /// Framework that executes the slash commands and components
    /// </summary>
    private readonly InteractionService _interactions;

    /// <summary>
    /// Provides the dependencies of the interaction modules
    /// </summary>
    private readonly IServiceProvider _serviceProvider;

    /// <summary>
    /// Settings of the connection to Discord
    /// </summary>
    private readonly DiscordOptions _options;

    /// <summary>
    /// Localized texts
    /// </summary>
    private readonly IStringLocalizer<SharedResources> _localizer;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<BotService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="BotService"/> class
    /// </summary>
    /// <param name="client">Client connected to Discord</param>
    /// <param name="interactions">Framework that executes the slash commands and components</param>
    /// <param name="serviceProvider">Provides the dependencies of the interaction modules</param>
    /// <param name="options">Settings of the connection to Discord</param>
    /// <param name="localizer">Localized texts</param>
    /// <param name="logger">Logger</param>
    public BotService(DiscordSocketClient client,
                      InteractionService interactions,
                      IServiceProvider serviceProvider,
                      IOptions<DiscordOptions> options,
                      IStringLocalizer<SharedResources> localizer,
                      ILogger<BotService> logger)
    {
        _client = client;
        _interactions = interactions;
        _serviceProvider = serviceProvider;
        _options = options.Value;
        _localizer = localizer;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Registers the slash commands with Discord once the client is ready
    /// </summary>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task OnReadyAsync()
    {
        // The event is raised again after every new session, but the commands only change with a deployment.
        _client.Ready -= OnReadyAsync;

        try
        {
            await _interactions.RegisterCommandsGloballyAsync();
        }
        catch (Exception exception)
        {
            _client.Ready += OnReadyAsync;

            _logger.LogError(exception, "The slash commands could not be registered; the next session tries again.");
        }
    }

    /// <summary>
    /// Executes an interaction in the language of the user who triggered it
    /// </summary>
    /// <param name="interaction">Interaction received from Discord</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task OnInteractionCreatedAsync(SocketInteraction interaction)
    {
        var culture = SupportedCultures.Resolve(interaction.UserLocale);

        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;

        await _interactions.ExecuteCommandAsync(new SocketInteractionContext(_client, interaction), _serviceProvider);
    }

    /// <summary>
    /// Logs a failed interaction and tells the user that it failed
    /// </summary>
    /// <param name="command">Executed command</param>
    /// <param name="context">Context of the interaction</param>
    /// <param name="result">Result of the execution</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task OnInteractionExecutedAsync(ICommandInfo? command, IInteractionContext context, Discord.Interactions.IResult result)
    {
        if (result.IsSuccess)
        {
            return;
        }

        _logger.LogWarning("The interaction {Command} failed with {Error}: {Reason}", command?.Name, result.Error, result.ErrorReason);

        var text = _localizer["CommandFailed"].Value;

        if (context.Interaction.HasResponded)
        {
            await context.Interaction.FollowupAsync(text, ephemeral: true);
        }
        else
        {
            await context.Interaction.RespondAsync(text, ephemeral: true);
        }
    }

    /// <summary>
    /// Forwards a log message of Discord.Net to the logger of the application
    /// </summary>
    /// <param name="message">Log message</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private Task OnLogAsync(LogMessage message)
    {
        _logger.Log(message.Severity.ToLogLevel(), message.Exception, "{Source}: {Message}", message.Source, message.Message ?? message.Exception?.Message);

        return Task.CompletedTask;
    }

    #endregion // Methods

    #region BackgroundService

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);

        await _client.StopAsync();
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (string.IsNullOrWhiteSpace(_options.Token))
        {
            _logger.LogWarning("No Discord token is configured, so the bot stays offline. Set {Setting} to connect it.",
                               $"{DiscordOptions.SectionName}:{nameof(DiscordOptions.Token)}");

            return;
        }

        _client.Log += OnLogAsync;
        _client.Ready += OnReadyAsync;
        _client.InteractionCreated += OnInteractionCreatedAsync;
        _interactions.Log += OnLogAsync;
        _interactions.InteractionExecuted += OnInteractionExecutedAsync;

        await _interactions.AddModulesAsync(typeof(BotService).Assembly, _serviceProvider);
        await _client.LoginAsync(TokenType.Bot, _options.Token);
        await _client.StartAsync();
    }

    #endregion // BackgroundService
}