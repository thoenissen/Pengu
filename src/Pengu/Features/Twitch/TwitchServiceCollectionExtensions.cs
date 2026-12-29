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
        services.AddScoped<TwitchSettingsService>();

        return services;
    }

    #endregion // Methods
}