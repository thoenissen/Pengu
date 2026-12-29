using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

using Npgsql;

namespace Pengu.Infrastructure.Database;

/// <summary>
/// Checks whether the database accepts connections
/// </summary>
/// <remarks>
/// The health endpoint is public. Simultaneous requests share one check, so they never open more than one connection.
/// This requires a single instance of the class.
/// </remarks>
public sealed class DatabaseHealthCheck : IHealthCheck
{
    #region Constants

    /// <summary>
    /// Seconds after which an attempt to connect fails
    /// </summary>
    private const int TimeoutSeconds = 5;

    #endregion // Constants

    #region Fields

    /// <summary>
    /// Protects <see cref="_runningCheck"/>
    /// </summary>
    private readonly Lock _lock = new();

    /// <summary>
    /// Settings of the connection to the database
    /// </summary>
    private readonly DatabaseOptions _options;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<DatabaseHealthCheck> _logger;

    /// <summary>
    /// Latest check, which is shared until it is completed
    /// </summary>
    private Task<bool>? _runningCheck;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseHealthCheck"/> class
    /// </summary>
    /// <param name="options">Settings of the connection to the database</param>
    /// <param name="logger">Logger</param>
    public DatabaseHealthCheck(IOptions<DatabaseOptions> options, ILogger<DatabaseHealthCheck> logger)
    {
        _options = options.Value;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Opens a connection to the database
    /// </summary>
    /// <returns><see langword="true"/> when the database accepted the connection</returns>
    private async Task<bool> CanConnectAsync()
    {
        try
        {
            // A pooled connection can be broken after a restart of the database and would report a false failure.
            var connectionString = new NpgsqlConnectionStringBuilder(_options.ConnectionString)
                                   {
                                       Pooling = false,
                                       Timeout = TimeoutSeconds
                                   }.ConnectionString;

            await using (var connection = new NpgsqlConnection(connectionString))
            {
                await connection.OpenAsync();
            }

            return true;
        }
        catch (Exception exception)
        {
            _logger.LogWarning("The database is not reachable: {Reason}", exception.Message);

            return false;
        }
    }

    #endregion // Methods

    #region IHealthCheck

    /// <inheritdoc/>
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        Task<bool> check;

        lock (_lock)
        {
            if (_runningCheck is null or { IsCompleted: true })
            {
                _runningCheck = CanConnectAsync();
            }

            check = _runningCheck;
        }

        // The check serves other requests as well, so a cancelled request only stops waiting for it.
        return await check.WaitAsync(cancellationToken)
                   ? HealthCheckResult.Healthy()
                   : new HealthCheckResult(context.Registration.FailureStatus, "The database is not reachable.");
    }

    #endregion // IHealthCheck
}