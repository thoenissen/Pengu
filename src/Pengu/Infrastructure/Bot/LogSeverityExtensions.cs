using Discord;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Extension methods of <see cref="LogSeverity"/>
/// </summary>
public static class LogSeverityExtensions
{
    #region Methods

    /// <summary>
    /// Converts the severity of a Discord.Net log message to the corresponding log level
    /// </summary>
    /// <param name="severity">Severity of the log message</param>
    /// <returns>Log level</returns>
    public static LogLevel ToLogLevel(this LogSeverity severity)
    {
        return severity switch
               {
                   LogSeverity.Critical => LogLevel.Critical,
                   LogSeverity.Error => LogLevel.Error,
                   LogSeverity.Warning => LogLevel.Warning,
                   LogSeverity.Info => LogLevel.Information,
                   LogSeverity.Verbose => LogLevel.Debug,
                   _ => LogLevel.Trace
               };
    }

    #endregion // Methods
}