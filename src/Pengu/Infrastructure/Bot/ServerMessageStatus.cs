namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Outcome of sending or editing a message
/// </summary>
public enum ServerMessageStatus
{
    /// <summary>
    /// Discord created or changed the message
    /// </summary>
    Sent,

    /// <summary>
    /// The message was certainly not created or changed, for a reason that passes by itself
    /// </summary>
    NotAvailable,

    /// <summary>
    /// The message was certainly not created or changed, for a reason that somebody has to correct
    /// </summary>
    Rejected,

    /// <summary>
    /// Discord did not confirm the message, so it may have been created or changed
    /// </summary>
    Unknown,

    /// <summary>
    /// The message or its channel does not exist anymore; only an edit has this outcome
    /// </summary>
    Missing
}