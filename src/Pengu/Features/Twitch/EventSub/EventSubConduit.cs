namespace Pengu.Features.Twitch.EventSub;

/// <summary>
/// Conduit that the application uses
/// </summary>
public sealed class EventSubConduit
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Client ID of the Twitch application that owns the conduit
    /// </summary>
    public required string ClientId { get; init; }

    /// <summary>
    /// Time at which this process created the conduit, or <see langword="null"/> when it existed before
    /// </summary>
    public DateTimeOffset? CreatedAt { get; init; }

    #endregion // Properties
}