using System.ComponentModel.DataAnnotations;

namespace Pengu.Features.Twitch;

/// <summary>
/// Received EventSub message
/// </summary>
public sealed class TwitchEvent
{
    #region Properties

    /// <summary>
    /// ID of the message; Twitch can deliver a message more than once
    /// </summary>
    [Key]
    public required string MessageId { get; set; }

    /// <summary>
    /// Type of the event
    /// </summary>
    public required string Type { get; set; }

    /// <summary>
    /// Whole message as it was received
    /// </summary>
    public required string Content { get; set; }

    /// <summary>
    /// Time of the receipt
    /// </summary>
    public DateTimeOffset ReceivedAt { get; set; }

    /// <summary>
    /// Time at which the event was processed, or <see langword="null"/> while it waits
    /// </summary>
    public DateTimeOffset? ProcessedAt { get; set; }

    #endregion // Properties
}