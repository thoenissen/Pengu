using Discord;

namespace Pengu.Infrastructure.Bot;

/// <summary>
/// Text or announcement channel of the server
/// </summary>
public sealed class ServerChannel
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
    /// Name of the category, or <see langword="null"/> when the channel has none
    /// </summary>
    public string? CategoryName { get; init; }

    /// <summary>
    /// Permissions of the bot in the channel
    /// </summary>
    public required ChannelPermissions Permissions { get; init; }

    #endregion // Properties
}