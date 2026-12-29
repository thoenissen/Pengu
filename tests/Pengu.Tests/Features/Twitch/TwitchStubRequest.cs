using Microsoft.AspNetCore.Http;

namespace Pengu.Tests.Features.Twitch;

/// <summary>
/// Request to the <see cref="TwitchServerStub"/>
/// </summary>
public sealed class TwitchStubRequest
{
    #region Properties

    /// <summary>
    /// Method and path without the parameters, for example <c>GET /helix/streams</c>
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Parameters of the address
    /// </summary>
    public required IQueryCollection Query { get; init; }

    #endregion // Properties
}