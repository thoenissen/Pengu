namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Result of sending or editing a message
/// </summary>
public sealed class ServerMessageResult
{
    #region Properties

    /// <summary>
    /// Outcome
    /// </summary>
    public required ServerMessageStatus Status { get; init; }

    /// <summary>
    /// ID of the channel that contains the message; only set for <see cref="ServerMessageStatus.Sent"/>
    /// </summary>
    public ulong? ChannelId { get; init; }

    /// <summary>
    /// ID of the message; only set for <see cref="ServerMessageStatus.Sent"/>
    /// </summary>
    public ulong? MessageId { get; init; }

    /// <summary>
    /// Description of the failure for the web interface, or <see langword="null"/> for <see cref="ServerMessageStatus.Sent"/>
    /// </summary>
    public string? Error { get; init; }

    #endregion // Properties
}