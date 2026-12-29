using Microsoft.Extensions.Options;

using Pengu.Infrastructure.Bot;
using Pengu.Infrastructure.Database;

namespace Pengu.Infrastructure.Hosting;

/// <summary>
/// Checks whether all required settings are present and names every missing one in a single message
/// </summary>
public sealed class RequiredSettingsValidator : IValidateOptions<RequiredSettings>
{
    #region Fields

    /// <summary>
    /// Configuration keys of the required settings
    /// </summary>
    private static readonly string[] _keys = [
                                                 $"ConnectionStrings:{DatabaseOptions.ConnectionStringName}",
                                                 DiscordOptions.TokenKey,
                                                 DiscordOptions.ServerIdKey,
                                                 DiscordOptions.ClientSecretKey
                                             ];

    /// <summary>
    /// Configuration of the application
    /// </summary>
    private readonly IConfiguration _configuration;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="RequiredSettingsValidator"/> class
    /// </summary>
    /// <param name="configuration">Configuration of the application</param>
    public RequiredSettingsValidator(IConfiguration configuration)
    {
        _configuration = configuration;
    }

    #endregion // Constructor

    #region IValidateOptions

    /// <inheritdoc/>
    public ValidateOptionsResult Validate(string? name, RequiredSettings options)
    {
        var missing = _keys.Where(key => string.IsNullOrWhiteSpace(_configuration[key]))
                           .Select(key => key.Replace(":", "__", StringComparison.Ordinal))
                           .ToList();

        return missing.Count == 0
                   ? ValidateOptionsResult.Success
                   : ValidateOptionsResult.Fail($"The following required environment variables are not set: {string.Join(", ", missing)}.");
    }

    #endregion // IValidateOptions
}