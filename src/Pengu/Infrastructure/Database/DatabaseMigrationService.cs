using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace Pengu.Infrastructure.Database;

/// <summary>
/// Creates or updates the database schema before any other hosted service starts
/// </summary>
public sealed class DatabaseMigrationService : IHostedLifecycleService
{
    #region Fields

    /// <summary>
    /// Time between two attempts to reach the database
    /// </summary>
    private static readonly TimeSpan _retryDelay = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Creates the service scope of an attempt
    /// </summary>
    private readonly IServiceScopeFactory _scopeFactory;

    /// <summary>
    /// Logger
    /// </summary>
    private readonly ILogger<DatabaseMigrationService> _logger;

    #endregion // Fields

    #region Constructor

    /// <summary>
    /// Initializes a new instance of the <see cref="DatabaseMigrationService"/> class
    /// </summary>
    /// <param name="scopeFactory">Creates the service scope of an attempt</param>
    /// <param name="logger">Logger</param>
    public DatabaseMigrationService(IServiceScopeFactory scopeFactory, ILogger<DatabaseMigrationService> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    #endregion // Constructor

    #region Methods

    /// <summary>
    /// Finds the reason why the database is temporarily not available
    /// </summary>
    /// <param name="exception">Exception of a failed attempt</param>
    /// <returns>The transient failure, or <see langword="null"/> when waiting does not fix the problem</returns>
    private static NpgsqlException? FindTransientFailure(Exception exception)
    {
        // Entity Framework Core can wrap the exception of the database driver.
        for (var current = exception; current != null; current = current.InnerException)
        {
            if (current is NpgsqlException { IsTransient: true } failure)
            {
                return failure;
            }
        }

        return null;
    }

    /// <summary>
    /// Applies the pending migrations
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>A <see cref="Task"/> representing the asynchronous operation</returns>
    private async Task MigrateAsync(CancellationToken cancellationToken)
    {
        await using (var scope = _scopeFactory.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<PenguDbContext>().Database;

            // With several hosts, the driver remembers the unreachable ones and would fail the next attempt without trying them.
            database.SetConnectionString(new NpgsqlConnectionStringBuilder(database.GetConnectionString())
                                         {
                                             HostRecheckSeconds = 0
                                         }.ConnectionString);

            await database.MigrateAsync(cancellationToken);
        }
    }

    #endregion // Methods

    #region IHostedService

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    #endregion // IHostedService

    #region IHostedLifecycleService

    /// <inheritdoc/>
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await MigrateAsync(cancellationToken);

                return;
            }
            catch (Exception exception) when (FindTransientFailure(exception) is { } failure)
            {
                _logger.LogWarning("The database is not reachable; the next attempt follows in {Delay} seconds: {Reason}",
                                   _retryDelay.TotalSeconds,
                                   failure.Message);
            }

            await Task.Delay(_retryDelay, cancellationToken);
        }
    }

    /// <inheritdoc/>
    public Task StartedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StoppingAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StoppedAsync(CancellationToken cancellationToken)
    {
        return Task.CompletedTask;
    }

    #endregion // IHostedLifecycleService
}