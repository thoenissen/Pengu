namespace Pengu.Infrastructure.Access;

/// <summary>
/// Last known result and running check of one user
/// </summary>
/// <remarks>
/// <see cref="AdministratorService"/> accesses all members under its lock.
/// </remarks>
public sealed class AdministratorCheck
{
    #region Properties

    /// <summary>
    /// Result of the last successful check
    /// </summary>
    public bool IsAdministrator { get; set; }

    /// <summary>
    /// Timestamp from before the last successful check, or <see langword="null"/> when there was none
    /// </summary>
    public long? CheckedAt { get; set; }

    /// <summary>
    /// Timestamp of the failure of the last check, or <see langword="null"/> when it did not fail
    /// </summary>
    public long? FailedAt { get; set; }

    /// <summary>
    /// Latest check, which is shared until it is completed
    /// </summary>
    public Task<bool>? Running { get; set; }

    #endregion // Properties
}