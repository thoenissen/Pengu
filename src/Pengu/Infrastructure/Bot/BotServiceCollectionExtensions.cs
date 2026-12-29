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
    /// Registers the Discord client, the interaction framework and the service that runs the bot
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguBot(this IServiceCollection services)
    {
        services.AddOptions<DiscordOptions>()
                .BindConfiguration(DiscordOptions.SectionName);

        services.AddSingleton(new DiscordSocketConfig
                              {
                                  GatewayIntents = GatewayIntents.Guilds
                              });
        services.AddSingleton<DiscordSocketClient>();
        services.AddSingleton(serviceProvider => new InteractionService(serviceProvider.GetRequiredService<DiscordSocketClient>()));
        services.AddSingleton<BotStatusProvider>();
        services.AddHostedService<BotService>();

        return services;
    }

    #endregion // Methods
}