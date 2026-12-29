namespace Pengu.Localization;

/// <summary>
/// Extension methods of <see cref="IServiceCollection"/> to configure the localization
/// </summary>
public static class LocalizationServiceCollectionExtensions
{
    #region Methods

    /// <summary>
    /// Registers the localized texts and selects the language of a request from the settings of the browser
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguLocalization(this IServiceCollection services)
    {
        services.AddLocalization();
        services.Configure<RequestLocalizationOptions>(options =>
                                                       {
                                                           string[] cultures = [.. SupportedCultures.All];

                                                           options.SetDefaultCulture(SupportedCultures.Default)
                                                                  .AddSupportedCultures(cultures)
                                                                  .AddSupportedUICultures(cultures);
                                                       });

        return services;
    }

    #endregion // Methods
}