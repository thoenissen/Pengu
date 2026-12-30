using Npgsql;

namespace Pengu.Infrastructure.Database;

/// <summary>
/// Classifies the failures of the database
/// </summary>
public static class DatabaseFailures
{
    #region Methods

    /// <summary>
    /// Finds the reason why the database is temporarily not available
    /// </summary>
    /// <param name="exception">Exception of a failed attempt</param>
    /// <returns>The transient failure, or <see langword="null"/> when waiting does not fix the problem</returns>
    public static NpgsqlException? FindTransient(Exception exception)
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

    #endregion // Methods
}