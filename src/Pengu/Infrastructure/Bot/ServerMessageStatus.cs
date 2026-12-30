namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Outcome of sending a message
/// </summary>
public enum ServerMessageStatus
{
    /// <summary>
    /// Discord created the message
    /// </summary>
    Sent,

    /// <summary>
    /// The message was certainly not created, for a reason that passes by itself
    /// </summary>
    NotAvailable,

    /// <summary>
    /// The message was certainly not created, for a reason that somebody has to correct
    /// </summary>
    Rejected,

    /// <summary>
    /// Discord did not confirm the message, so it may have been created
    /// </summary>
    Unknown
}