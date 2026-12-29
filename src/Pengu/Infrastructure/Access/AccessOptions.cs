namespace Pengu.Infrastructure.Access;

/// <summary>
/// Times of the permission check. They are not bound to the configuration, so they are no settings of the application.
/// </summary>
/// <remarks>
/// Together they have to keep the limit of five minutes after which a user who lost the permission has no access anymore.
/// </remarks>
public sealed class AccessOptions
{
    #region Properties

    /// <summary>
    /// Time for which a result is reused without asking Discord
    /// </summary>
    public TimeSpan CacheDuration { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Time for which a positive result is reused when Discord cannot be asked
    /// </summary>
    public TimeSpan MaximumAge { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>
    /// Time after a failed request during which Discord is not asked again
    /// </summary>
    public TimeSpan FailureDuration { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Time between two checks of an open connection
    /// </summary>
    public TimeSpan CheckInterval { get; set; } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Longest duration of one check at Discord and of reading the client ID
    /// </summary>
    public TimeSpan RequestTimeout { get; set; } = TimeSpan.FromSeconds(10);

    #endregion // Properties
}