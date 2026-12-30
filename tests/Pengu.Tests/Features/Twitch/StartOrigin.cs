namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Origin of a recorded start
/// </summary>
public enum StartOrigin
{
    /// <summary>
    /// The start is recorded by its event
    /// </summary>
    Event,

    /// <summary>
    /// The reconciliation records a start whose event was given up
    /// </summary>
    GivenUpEvent,

    /// <summary>
    /// The reconciliation records a start, and the event of another stream was given up
    /// </summary>
    EventOfOtherStream,

    /// <summary>
    /// The reconciliation records a start whose event was given up for another notification
    /// </summary>
    EventOfOtherNotification,

    /// <summary>
    /// The reconciliation records a start whose event was processed without an effect
    /// </summary>
    ProcessedEvent,

    /// <summary>
    /// The reconciliation records a start without an event
    /// </summary>
    Discovery
}