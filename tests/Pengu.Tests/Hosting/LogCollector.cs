using System.Collections.Concurrent;

using Microsoft.Extensions.Logging;

namespace Pengu.Tests.Hosting;

/// <summary>
/// Collects all log entries of the application
/// </summary>
public sealed class LogCollector : ILoggerProvider, ILogger
{
    #region Fields

    /// <summary>
    /// Collected entries
    /// </summary>
    private readonly ConcurrentQueue<string> _entries = new();

    #endregion // Fields

    #region Methods

    /// <summary>
    /// Joins the entries
    /// </summary>
    /// <returns>Text of all entries including their exceptions</returns>
    public string GetText()
    {
        return string.Join(Environment.NewLine, _entries);
    }

    #endregion // Methods

    #region ILoggerProvider

    /// <inheritdoc/>
    public ILogger CreateLogger(string categoryName)
    {
        return this;
    }

    #endregion // ILoggerProvider

    #region ILogger

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        _entries.Enqueue($"{state}");

        return null;
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel)
    {
        return true;
    }

    /// <inheritdoc/>
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        _entries.Enqueue($"{formatter(state, exception)} {exception}");

        // The console writes the values of an entry as well, which can be more than its text.
        if (state is IEnumerable<KeyValuePair<string, object?>> values)
        {
            _entries.Enqueue(string.Join(' ', values.Select(value => $"{value.Key}={value.Value}")));
        }
    }

    #endregion // ILogger

    #region IDisposable

    /// <inheritdoc/>
    public void Dispose()
    {
    }

    #endregion // IDisposable
}