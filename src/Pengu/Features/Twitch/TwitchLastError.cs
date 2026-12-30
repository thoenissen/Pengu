using Microsoft.EntityFrameworkCore;

namespace Pengu.Features.Twitch;

/// <summary>
/// Stores the last error of the notifications
/// </summary>
public static class TwitchLastError
{
    #region Methods

    /// <summary>
    /// Stores the reason why a message could not be sent or changed when it differs from the stored one
    /// </summary>
    /// <param name="notifications">Notification</param>
    /// <param name="error">Reason, or <see langword="null"/> when a message was sent</param>
    /// <param name="cancellationToken">Cancellation token</param>
    /// <returns><see langword="true"/> when the reason has changed</returns>
    public static async Task<bool> StoreAsync(IQueryable<TwitchNotification> notifications, string? error, CancellationToken cancellationToken)
    {
        return await notifications.Where(notification => notification.LastError != error)
                                  .ExecuteUpdateAsync(setters => setters.SetProperty(notification => notification.LastError, error), cancellationToken) > 0;
    }

    #endregion // Methods
}