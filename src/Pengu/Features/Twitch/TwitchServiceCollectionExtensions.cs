using Microsoft.Extensions.DependencyInjection.Extensions;

using Pengu.Features.Twitch.Api;
using Pengu.Features.Twitch.EventSub;

namespace Pengu.Features.Twitch;

/// <summary>
/// Extension methods of <see cref="IServiceCollection"/> to register the Twitch feature
/// </summary>
public static class TwitchServiceCollectionExtensions
{
    #region Methods

    /// <summary>
    /// Registers the services of the Twitch feature
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguTwitch(this IServiceCollection services)
    {
        services.AddOptions<TwitchOptions>();
        services.AddHttpClient(TwitchTokenProvider.HttpClientName);
        services.AddHttpClient(TwitchImageService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
                                                          {
                                                              AllowAutoRedirect = false
                                                          });
        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<TwitchTokenProvider>();
        services.AddSingleton<TwitchApiClient>();
        services.AddSingleton<TwitchSignals>();
        services.AddSingleton<TwitchConnection>();
        services.AddSingleton<TwitchCoverage>();
        services.AddScoped<TwitchSettingsService>();
        services.AddScoped<TwitchCredentialsCheckService>();
        services.AddScoped<TwitchNotificationService>();
        services.AddScoped<TwitchStreamRecorder>();
        services.AddScoped<TwitchReconciler>();
        services.AddScoped<TwitchImageService>();
        services.AddScoped<TwitchAnnouncer>();
        services.AddScoped<TwitchMessageUpdater>();
        services.AddHostedService<EventSubService>();
        services.AddHostedService<TwitchEventService>();

        return services;
    }

    #endregion // Methods
}