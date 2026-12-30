namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Conduit of the <see cref="TwitchServerStub"/> with its shard
/// </summary>
public sealed class TwitchStubConduit
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Client ID of the owner
    /// </summary>
    public required string ClientId { get; init; }

    /// <summary>
    /// ID of the assigned session, or <see langword="null"/> when none was assigned
    /// </summary>
    public string? SessionId { get; set; }

    /// <summary>
    /// Status of the shard
    /// </summary>
    public string ShardStatus { get; set; } = "websocket_disconnected";

    #endregion // Properties
}