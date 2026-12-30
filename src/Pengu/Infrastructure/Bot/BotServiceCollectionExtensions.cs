using System.Globalization;

using Discord;
using Discord.Interactions;
using Discord.WebSocket;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Extension methods of <see cref="IServiceCollection"/> to register the Discord bot
/// </summary>
public static class BotServiceCollectionExtensions
{
    #region Methods

    /// <summary>
    /// Registers the settings of Discord, the client, the interaction framework, the service that runs the bot and the
    /// services that ask Discord
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguBot(this IServiceCollection services)
    {
        services.AddOptions<DiscordOptions>()
                .Configure<IConfiguration>((options, configuration) =>
                                           {
                                               options.Token = configuration[DiscordOptions.TokenKey];
                                               options.ServerId = ParseServerId(configuration[DiscordOptions.ServerIdKey]);
                                               options.ClientSecret = configuration[DiscordOptions.ClientSecretKey];
                                           })
                .Validate<IConfiguration>((options, configuration) => options.ServerId > 0 || string.IsNullOrWhiteSpace(configuration[DiscordOptions.ServerIdKey]),
                                          "The environment variable Discord__ServerId does not contain a valid server ID.")
                .Validate(options => string.IsNullOrWhiteSpace(options.Token) || options.Token.All(IsTokenCharacter),
                          "The environment variable Discord__Token contains characters that a bot token cannot contain.")
                .ValidateOnStart();

        services.AddSingleton(new DiscordSocketConfig
                              {
                                  GatewayIntents = GatewayIntents.Guilds
                              });
        services.AddSingleton<DiscordSocketClient>();
        services.AddSingleton(serviceProvider => new InteractionService(serviceProvider.GetRequiredService<DiscordSocketClient>()));
        services.AddSingleton<BotStatusProvider>();
        services.AddSingleton<ServerDirectoryProvider>();
        services.AddSingleton<ServerMessageSender>();
        services.AddSingleton<ServerAdministratorSource>();
        services.AddSingleton<DiscordApplicationProvider>();
        services.AddHostedService<BotService>();

        return services;
    }

    /// <summary>
    /// Reads the ID of the server
    /// </summary>
    /// <param name="value">Configured value</param>
    /// <returns>ID of the server, or 0 when the value is missing or malformed</returns>
    private static ulong ParseServerId(string? value)
    {
        return ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var serverId)
                   ? serverId
                   : 0;
    }

    /// <summary>
    /// Checks whether a bot token can contain a character. A token with any other character cannot be sent as a header,
    /// and the resulting exception would quote it.
    /// </summary>
    /// <param name="character">Character</param>
    /// <returns><see langword="true"/> when the character is allowed</returns>
    private static bool IsTokenCharacter(char character)
    {
        return char.IsAsciiLetterOrDigit(character) || character is '.' or '_' or '-';
    }

    #endregion // Methods
}