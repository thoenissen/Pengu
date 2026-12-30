using System.Data.Common;

using Microsoft.EntityFrameworkCore.Diagnostics;

using Npgsql;

namespace Pengu.Tests.Infrastructure.Database;

/// <summary>
/// Fails selected commands like a database that is temporarily not reachable
/// </summary>
public sealed class DatabaseFailureInterceptor : DbCommandInterceptor
{
    #region Fields

    /// <summary>
    /// Selects the commands that fail by their text
    /// </summary>
    private volatile Func<string, bool>? _selector;

    /// <summary>
    /// Number of failed commands
    /// </summary>
    private int _failures;

    #endregion // Fields

    #region Properties

    /// <summary>
    /// Selects the commands that fail by their text, or <see langword="null"/> when none fails
    /// </summary>
    public Func<string, bool>? Selector
    {
        get => _selector;
        set => _selector = value;
    }

    /// <summary>
    /// Number of failed commands
    /// </summary>
    public int Failures => Volatile.Read(ref _failures);

    #endregion // Properties

    #region Methods

    /// <summary>
    /// Throws when the command is selected
    /// </summary>
    /// <param name="command">Command</param>
    private void FailSelected(DbCommand command)
    {
        if (_selector?.Invoke(command.CommandText) == true)
        {
            Interlocked.Increment(ref _failures);

            throw new NpgsqlException("Simulated failure", new IOException("Simulated failure"));
        }
    }

    #endregion // Methods

    #region DbCommandInterceptor

    /// <inheritdoc/>
    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        FailSelected(command);

        return ValueTask.FromResult(result);
    }

    /// <inheritdoc/>
    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
    {
        FailSelected(command);

        return result;
    }

    /// <inheritdoc/>
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        FailSelected(command);

        return ValueTask.FromResult(result);
    }

    #endregion // DbCommandInterceptor
}