namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Subscription of the <see cref="TwitchServerStub"/>
/// </summary>
public sealed class TwitchStubSubscription
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public string Id { get; } = $"{Guid.NewGuid()}";

    /// <summary>
    /// ID of the conduit
    /// </summary>
    public required string ConduitId { get; init; }

    /// <summary>
    /// Type of the events
    /// </summary>
    public required string Type { get; init; }

    /// <summary>
    /// Version of the type
    /// </summary>
    public required string Version { get; init; }

    /// <summary>
    /// User ID of the channel
    /// </summary>
    public required string Channel { get; init; }

    /// <summary>
    /// Time of the creation
    /// </summary>
    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>
    /// Status
    /// </summary>
    public string Status { get; set; } = "enabled";

    #endregion // Properties
}