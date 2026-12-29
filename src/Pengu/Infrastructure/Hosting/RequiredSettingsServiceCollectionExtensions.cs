using Microsoft.Extensions.Options;

namespace Pengu.Infrastructure.Hosting;

/// <summary>
/// Extension methods of <see cref="IServiceCollection"/> to check the required settings
/// </summary>
public static class RequiredSettingsServiceCollectionExtensions
{
    #region Methods

    /// <summary>
    /// Stops the application on startup when a required setting is missing
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguRequiredSettings(this IServiceCollection services)
    {
        services.AddSingleton<IValidateOptions<RequiredSettings>, RequiredSettingsValidator>();
        services.AddOptions<RequiredSettings>()
                .ValidateOnStart();

        return services;
    }

    #endregion // Methods
}