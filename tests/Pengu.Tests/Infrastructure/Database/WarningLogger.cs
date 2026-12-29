using System.Threading.Channels;

using Microsoft.Extensions.Logging;

using Pengu.Infrastructure.Database;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Collects the warnings of <see cref="DatabaseMigrationService"/>, so that a test can wait for a failed attempt
/// </summary>
public sealed class WarningLogger : ILogger<DatabaseMigrationService>
{
    #region Fields

    /// <summary>
    /// Collected warnings
    /// </summary>
    private readonly Channel<string> _warnings = Channel.CreateUnbounded<string>();

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Waits for the next warning
    /// </summary>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns>Text of the warning</returns>
    public async Task<string> WaitForWarningAsync(CancellationToken cancellationToken)
    {
        return await _warnings.Reader.ReadAsync(cancellationToken);
    }

    #endregion // Methods

    #region ILogger

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        return null;
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel)
    {
        return logLevel == LogLevel.Warning;
    }

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        if (IsEnabled(logLevel))
        {
            _warnings.Writer.TryWrite(formatter(state, exception));
        }
    }

    #endregion // ILogger
}