namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Live stream of the <see cref="TwitchServerStub"/>
/// </summary>
public sealed class TwitchStubStream
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// Start
    /// </summary>
    public required DateTimeOffset StartedAt { get; init; }

    #endregion // Properties
}