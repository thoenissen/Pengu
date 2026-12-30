namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Channels and roles of the server that can be selected in the web interface
/// </summary>
public sealed class ServerDirectory
{
    #region Properties

    /// <summary>
    /// Text and announcement channels in the order of Discord
    /// </summary>
    public required IReadOnlyList<ServerChannel> Channels { get; init; }

    /// <summary>
    /// Roles except the one for everybody, the highest one first
    /// </summary>
    public required IReadOnlyList<ServerRole> Roles { get; init; }

    #endregion // Properties
}