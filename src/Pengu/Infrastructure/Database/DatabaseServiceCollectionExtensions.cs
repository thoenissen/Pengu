using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;

using Npgsql;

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
                .Validate(options => string.IsNullOrWhiteSpace(options.ConnectionString) || IsWellFormed(options.ConnectionString),
                          $"The environment variable ConnectionStrings__{DatabaseOptions.ConnectionStringName} does not contain a valid PostgreSQL connection string.")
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

    /// <summary>
    /// Checks whether a connection can be created from a connection string, without opening it
    /// </summary>
    /// <param name="connectionString">Connection string</param>
    /// <returns><see langword="true"/> when the connection string is valid</returns>
    private static bool IsWellFormed(string? connectionString)
    {
        try
        {
            // The connection string builder does not check the hosts, only the connection does.
            using (new NpgsqlConnection(connectionString))
            {
                return true;
            }
        }
        catch (Exception)
        {
            // The exception is dropped on purpose: it can quote a part of the password.
            return false;
        }
    }

    #endregion // Methods
}