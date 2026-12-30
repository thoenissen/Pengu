namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Role of the server
/// </summary>
public sealed class ServerRole
{
    #region Properties

    /// <summary>
    /// ID
    /// </summary>
    public required ulong Id { get; init; }

    /// <summary>
    /// Name
    /// </summary>
    public required string Name { get; init; }

    /// <summary>
    /// Value indicating whether everybody can mention the role
    /// </summary>
    public required bool IsMentionable { get; init; }

    #endregion // Properties
}