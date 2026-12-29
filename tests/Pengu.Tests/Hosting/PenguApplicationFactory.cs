using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Pengu.Infrastructure.Database;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Starts the application under test with a given connection string
/// </summary>
public sealed class PenguApplicationFactory : WebApplicationFactory<Program>
{
    #region Constants

    /// <summary>
    /// Connection string of a database that refuses every connection
    /// </summary>
    public const string UnreachableConnectionString = "Host=127.0.0.1;Port=1;Database=pengu;Username=pengu;Password=pengu";

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Connection string of the database
    /// </summary>
    private readonly string _connectionString;

    /// <summary>
    /// Logger that replaces the one of the migration service
    /// </summary>
    private readonly ILogger<DatabaseMigrationService>? _migrationLogger;

    /// <summary>
    /// Value indicating whether the application starts without a database
    /// </summary>
    private readonly bool _withoutDatabase;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="PenguApplicationFactory"/> class
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="migrationLogger">Logger that replaces the one of the migration service</param>
    public PenguApplicationFactory(string connectionString, ILogger<DatabaseMigrationService>? migrationLogger = null)
        : this(connectionString, migrationLogger, false)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="PenguApplicationFactory"/> class
    /// </summary>
    /// <param name="connectionString">Connection string of the database</param>
    /// <param name="migrationLogger">Logger that replaces the one of the migration service</param>
    /// <param name="withoutDatabase">Value indicating whether the application starts without a database</param>
    private PenguApplicationFactory(string connectionString, ILogger<DatabaseMigrationService>? migrationLogger, bool withoutDatabase)
    {
        _connectionString = connectionString;
        _migrationLogger = migrationLogger;
        _withoutDatabase = withoutDatabase;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Creates an application that starts although its database is not reachable. It neither migrates the database nor
    /// stores its Data Protection keys there.
    /// </summary>
    /// <returns>Factory of the application</returns>
    public static PenguApplicationFactory CreateWithoutDatabase()
    {
        return new PenguApplicationFactory(UnreachableConnectionString, null, true);
    }

    #endregion // Methods

    #region WebApplicationFactory

    /// <inheritdoc/>
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting($"ConnectionStrings:{DatabaseOptions.ConnectionStringName}", _connectionString);

        builder.ConfigureTestServices(services =>
                                      {
                                          if (_migrationLogger != null)
                                          {
                                              services.AddSingleton(_migrationLogger);
                                          }

                                          if (_withoutDatabase)
                                          {
                                              services.Remove(services.Single(service => service.ImplementationType == typeof(DatabaseMigrationService)));
                                              services.AddDataProtection()
                                                      .UseEphemeralDataProtectionProvider();
                                          }
                                      });
    }

    #endregion // WebApplicationFactory
}