namespace Pengu.Infrastructure.Database;

/// <summary>
/// Settings of the connection to the database
/// </summary>
public sealed class DatabaseOptions
{
    #region Constants

    /// <summary>
    /// Name of the connection string
    /// </summary>
    public const string ConnectionStringName = "Database";

    #endregion // Constants

    #region Properties

    /// <summary>
    /// PostgreSQL connection string; the application does not start when it is empty or malformed
    /// </summary>
    public string? ConnectionString { get; set; }

    #endregion // Properties
}