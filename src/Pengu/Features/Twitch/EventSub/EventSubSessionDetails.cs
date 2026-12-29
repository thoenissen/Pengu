namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Session of a welcome or reconnect message
/// </summary>
public sealed class EventSubSessionDetails
{
    #region Properties

    /// <summary>
    /// ID of the session
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Seconds within which Twitch sends at least one message
    /// </summary>
    public int? KeepaliveTimeoutSeconds { get; init; }

    /// <summary>
    /// Address of the connection that replaces the current one; must not be logged
    /// </summary>
    public string? ReconnectUrl { get; init; }

    #endregion // Properties
}