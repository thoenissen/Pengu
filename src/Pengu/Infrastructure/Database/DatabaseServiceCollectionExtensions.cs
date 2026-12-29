using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

namespace Pengu.Infrastructure.Database;

/// <summary>
/// Extension methods of <see cref="IServiceCollection"/> to register the database
/// </summary>
public static class DatabaseServiceCollectionExtensions
{
    #region Methods

    /// <summary>
    /// Registers the database, the service that migrates it and the Data Protection keys stored in it
    /// </summary>
    /// <param name="services">Service collection</param>
    /// <returns>The service collection</returns>
    public static IServiceCollection AddPenguDatabase(this IServiceCollection services)
    {
        services.AddOptions<DatabaseOptions>()
                .Configure<IConfiguration>((options, configuration) => options.ConnectionString = configuration.GetConnectionString(DatabaseOptions.ConnectionStringName))
                .Validate(options => string.IsNullOrWhiteSpace(options.ConnectionString) == false,
                          $"The environment variable ConnectionStrings__{DatabaseOptions.ConnectionStringName} is not set.")
                .ValidateOnStart();

        // The connection string is not read from the validated options, because "dotnet ef" creates the context without one.
        services.AddDbContext<PenguDbContext>((serviceProvider, options) => options.UseNpgsql(serviceProvider.GetRequiredService<IConfiguration>()
                                                                                                             .GetConnectionString(DatabaseOptions.ConnectionStringName)));

        services.AddHostedService<DatabaseMigrationService>();
        services.AddSingleton<DatabaseHealthCheck>();

        // Without a fixed name the keys would be bound to the content root of the application.
        services.AddDataProtection()
                .SetApplicationName("Pengu")
                .PersistKeysToDbContext<PenguDbContext>();

        return services;
    }

    #endregion // Methods
}